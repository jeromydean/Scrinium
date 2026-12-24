using System.Runtime.InteropServices;
using SkiaSharp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Makes the copy of a page that OCR reads when the page itself gave little or nothing (ING-10): cleaned to black and
/// white, turned upright, on a canvas large enough that no corner is cut off, wrapped in a one-page PDF.
/// </summary>
public static class PageStraightener
{
  /// <summary>The copy's file name in the output directory.</summary>
  public const string OutputFileName = "straightened.pdf";

  /// <summary>
  /// The sharpness below which the page has no text lines to straighten. Measured: 42 and more for text, 12 for a
  /// photo-like page, 0 for a blank one. White noise reaches 31 and only costs a second read.
  /// </summary>
  public const double MinSharpness = 20;

  /// <summary>Straightens a one-page PDF into <paramref name="outputDirectory"/>, in the <c>render</c> child process.</summary>
  /// <param name="pagePdf">The page PDF's bytes.</param>
  /// <param name="outputDirectory">An existing directory for the copy.</param>
  /// <returns>The manifest, not yet saved; without a copy when the page has no text lines.</returns>
  /// <exception cref="Core.Ingestion.IngestionRejectedException">The PDF can't be read or rendered.</exception>
  public static RenderManifest Run(byte[] pagePdf, string outputDirectory)
  {
    ArgumentNullException.ThrowIfNull(pagePdf);
    ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

    using (PdfPageRenderer document = PdfPageRenderer.Open(pagePdf))
    {
      GrayImage page = document.RenderForOcr(0);
      StraightenedPageFile? file = null;
      if (Straighten(page) is (GrayImage image, double degrees))
      {
        File.WriteAllBytes(Path.Combine(outputDirectory, OutputFileName), ToPdf(image));
        file = new StraightenedPageFile(OutputFileName, degrees, image.Width, image.Height, page.Width, page.Height);
      }

      return new RenderManifest(RenderManifest.Rendered, null, document.PageCount, [], file);
    }
  }

  /// <summary>Straightens a page; <c>null</c> when no text lines were found on it.</summary>
  /// <param name="page">The page as displayed, on white.</param>
  public static (GrayImage Image, double SkewDegrees)? Straighten(GrayImage page)
  {
    ArgumentNullException.ThrowIfNull(page);
    GrayImage clean = PageCleaner.Clean(page);
    (double degrees, double sharpness) = SkewEstimator.Measure(clean);
    return sharpness < MinSharpness ? null : (Rotate(clean, degrees), degrees);
  }

  /// <summary>Turns the image clockwise by <paramref name="degrees"/> around its center, on white, growing the canvas to hold all of it.</summary>
  public static GrayImage Rotate(GrayImage image, double degrees)
  {
    ArgumentNullException.ThrowIfNull(image);
    (double sin, double cos) = Math.SinCos(Math.Abs(degrees) * Math.PI / 180);
    int width = (int)Math.Ceiling((image.Width * cos) + (image.Height * sin));
    int height = (int)Math.Ceiling((image.Width * sin) + (image.Height * cos));
    using (SKBitmap source = ToBitmap(image))
    using (SKImage picture = SKImage.FromBitmap(source))
    using (SKBitmap target = new(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque)))
    using (SKCanvas canvas = new(target))
    {
      canvas.Clear(SKColors.White);
      canvas.Translate(width / 2f, height / 2f);
      canvas.RotateDegrees((float)degrees);
      canvas.Translate(-image.Width / 2f, -image.Height / 2f);
      // SkiaSharp samples the nearest pixel unless told otherwise, which leaves the letters jagged.
      canvas.DrawImage(picture, 0, 0, new SKSamplingOptions(SKCubicResampler.Mitchell));
      canvas.Flush();
      return FromBitmap(target);
    }
  }

  /// <summary>The image as a 1-bit, one-page PDF of one pixel per 1/300 inch.</summary>
  public static byte[] ToPdf(GrayImage image)
  {
    ArgumentNullException.ThrowIfNull(image);
    int stride = (image.Width + 7) / 8;
    byte[] bits = new byte[stride * image.Height];
    for (int y = 0; y < image.Height; y++)
    {
      for (int x = 0; x < image.Width; x++)
      {
        if (image.Pixels[(y * image.Width) + x] >= 128)
        {
          bits[(y * stride) + (x / 8)] |= (byte)(0x80 >> (x % 8));
        }
      }
    }

    PdfImage embedded = new(image.Width, image.Height, "/DeviceGray", 1, PdfImage.FlateDecode, PdfImagePage.Deflate(bits));
    return PdfImagePage.Create(embedded, image.Width * 72 / RenderLimits.OcrDpi, image.Height * 72 / RenderLimits.OcrDpi);
  }

  /// <summary>Converts any bitmap to gray without row padding.</summary>
  public static GrayImage FromBitmap(SKBitmap bitmap)
  {
    ArgumentNullException.ThrowIfNull(bitmap);
    using (SKBitmap gray = new(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Gray8, SKAlphaType.Opaque)))
    using (SKCanvas canvas = new(gray))
    {
      canvas.Clear(SKColors.White);
      canvas.DrawBitmap(bitmap, 0, 0);
      canvas.Flush();
      byte[] pixels = new byte[bitmap.Width * bitmap.Height];
      ReadOnlySpan<byte> samples = gray.GetPixelSpan();
      for (int y = 0; y < bitmap.Height; y++)
      {
        samples.Slice(y * gray.RowBytes, bitmap.Width).CopyTo(pixels.AsSpan(y * bitmap.Width));
      }

      return new GrayImage(bitmap.Width, bitmap.Height, pixels);
    }
  }

  private static SKBitmap ToBitmap(GrayImage image)
  {
    SKBitmap bitmap = new(new SKImageInfo(image.Width, image.Height, SKColorType.Gray8, SKAlphaType.Opaque));
    for (int y = 0; y < image.Height; y++)
    {
      Marshal.Copy(image.Pixels, y * image.Width, bitmap.GetPixels() + (y * bitmap.RowBytes), image.Width);
    }

    return bitmap;
  }
}