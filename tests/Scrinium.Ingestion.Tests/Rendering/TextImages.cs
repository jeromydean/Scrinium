using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

/// <summary>Synthetic gray page images with stripes for text lines, tilted by a known angle.</summary>
internal static class TextImages
{
  /// <summary>
  /// Ragged rows of small dark blocks, like lines of words, on a sheet turned counter-clockwise by
  /// <paramref name="degrees"/> on a background of <paramref name="around"/>.
  /// </summary>
  public static GrayImage Page(double degrees, byte ink = 0, byte paper = 255, byte around = 255, int width = 1200, int height = 1600)
  {
    using (SKBitmap bitmap = new(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque)))
    using (SKCanvas canvas = new(bitmap))
    using (SKPaint sheet = new() { Color = new SKColor(paper, paper, paper) })
    using (SKPaint word = new() { Color = new SKColor(ink, ink, ink), IsAntialias = true })
    {
      canvas.Clear(new SKColor(around, around, around));
      canvas.Translate(width / 2f, height / 2f);
      canvas.RotateDegrees((float)-degrees);
      canvas.Scale(0.7f);
      canvas.Translate(-width / 2f, -height / 2f);
      canvas.DrawRect(0, 0, width, height, sheet);
      Random random = new(7);
      for (int y = 120; y < height - 120; y += 48)
      {
        for (int x = 100; x < width - 200;)
        {
          int length = random.Next(30, 120);
          for (int letter = 0; letter < length; letter += 14)
          {
            canvas.DrawRect(x + letter, y, 9, 22, word);
          }

          x += length + 24;
        }
      }

      canvas.Flush();
      return PageStraightener.FromBitmap(bitmap);
    }
  }

  /// <summary>An image of one gray.</summary>
  public static GrayImage Flat(int width, int height, byte gray)
  {
    byte[] pixels = new byte[width * height];
    Array.Fill(pixels, gray);
    return new GrayImage(width, height, pixels);
  }

  /// <summary>Returns the image with a rectangle filled.</summary>
  public static GrayImage WithBox(GrayImage image, int left, int top, int right, int bottom, byte gray)
  {
    byte[] pixels = (byte[])image.Pixels.Clone();
    for (int y = top; y < bottom; y++)
    {
      pixels.AsSpan((y * image.Width) + left, right - left).Fill(gray);
    }

    return new GrayImage(image.Width, image.Height, pixels);
  }

  /// <summary>The gray at a point.</summary>
  public static byte At(GrayImage image, int x, int y) => image.Pixels[(y * image.Width) + x];

  /// <summary>The page as a one-page PDF at 300 DPI.</summary>
  public static byte[] Pdf(GrayImage image) =>
    PdfImagePage.Create(
      new PdfImage(image.Width, image.Height, "/DeviceGray", 8, PdfImage.FlateDecode, PdfImagePage.Deflate(image.Pixels)),
      image.Width * 72 / RenderLimits.OcrDpi,
      image.Height * 72 / RenderLimits.OcrDpi);
}