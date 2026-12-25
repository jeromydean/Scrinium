using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;

namespace Scrinium.Containers.Tests;

/// <summary>
/// One-page PDFs that hold only a picture of a page, like the page PDF Split stores for a scan or a photo (ING-3).
/// Synthetic text only.
/// </summary>
internal static class SyntheticScans
{
  // An A4 page at 200 DPI: enough for Tesseract, small enough to keep the tests fast.
  private const int Width = 1654;
  private const int Height = 2339;
  private const float FontSize = 44;
  private const float LineHeight = 70;
  private const float TextLeft = 160;
  private const float TiltedTextTop = 700;
  private const float TiltedScale = 0.8f;

  /// <summary>
  /// A page with <paramref name="lines"/> drawn in black on white, turned clockwise by <paramref name="rotation"/> degrees
  /// (0, 90, 180 or 270) and then counter-clockwise by <paramref name="tilt"/> degrees.
  /// </summary>
  public static byte[] Page(IReadOnlyList<string> lines, int rotation = 0, float tilt = 0)
  {
    ArgumentNullException.ThrowIfNull(lines);
    if (rotation is not (0 or 90 or 180 or 270))
    {
      throw new ArgumentOutOfRangeException(nameof(rotation), rotation, "The rotation must be 0, 90, 180 or 270 degrees.");
    }

    bool sideways = rotation is 90 or 270;
    using (SKBitmap bitmap = new(sideways ? Height : Width, sideways ? Width : Height))
    {
      using (SKCanvas canvas = new(bitmap))
      using (SKFont font = new(SKTypeface.Default, FontSize))
      using (SKPaint paint = new() { Color = SKColors.Black, IsAntialias = true })
      {
        canvas.Clear(SKColors.White);
        canvas.Translate(bitmap.Width / 2f, bitmap.Height / 2f);
        canvas.RotateDegrees(rotation - tilt);
        canvas.Translate(-Width / 2f, -Height / 2f);
        float y = 200;
        foreach (string line in lines)
        {
          canvas.DrawText(line, TextLeft, y, font, paint);
          y += LineHeight;
        }
      }

      return Wrap(bitmap);
    }
  }

  /// <summary>
  /// A sheet with <paramref name="lines"/>, a little smaller than the page and turned counter-clockwise by
  /// <paramref name="degrees"/>, on a dark background as a scanner lid or a rotated picture leaves it (ING-10).
  /// </summary>
  public static byte[] Tilted(IReadOnlyList<string> lines, float degrees)
  {
    ArgumentNullException.ThrowIfNull(lines);
    using (SKBitmap bitmap = new(Width, Height))
    {
      using (SKCanvas canvas = new(bitmap))
      using (SKFont font = new(SKTypeface.Default, FontSize))
      using (SKPaint ink = new() { Color = SKColors.Black, IsAntialias = true })
      using (SKPaint paper = new() { Color = SKColors.White, IsAntialias = true })
      {
        canvas.Clear(new SKColor(1, 38, 82));
        canvas.Translate(Width / 2f, Height / 2f);
        canvas.RotateDegrees(-degrees);
        canvas.Scale(TiltedScale);
        canvas.Translate(-Width / 2f, -Height / 2f);
        canvas.DrawRect(0, 0, Width, Height, paper);
        float y = TiltedTextTop;
        foreach (string line in lines)
        {
          canvas.DrawText(line, TextLeft, y, font, ink);
          y += LineHeight;
        }
      }

      return Wrap(bitmap);
    }
  }

  /// <summary>
  /// Where the first line of a <see cref="Tilted"/> sheet starts (left end of its baseline) before the sheet is turned,
  /// on an image of the page with the given size.
  /// </summary>
  public static SKPoint TiltedTextStart(double imageWidth, double imageHeight)
  {
    double x = 0.5 + (((TextLeft / Width) - 0.5) * TiltedScale);
    double y = 0.5 + (((TiltedTextTop / Height) - 0.5) * TiltedScale);
    return new SKPoint((float)(x * imageWidth), (float)(y * imageHeight));
  }

  /// <summary>A PDF with one <see cref="Page"/> per entry of <paramref name="pages"/>.</summary>
  public static byte[] Document(IReadOnlyList<IReadOnlyList<string>> pages)
  {
    ArgumentNullException.ThrowIfNull(pages);
    using (PdfDocument document = new())
    using (MemoryStream output = new())
    {
      foreach (IReadOnlyList<string> lines in pages)
      {
        using (MemoryStream page = new(Page(lines)))
        using (PdfDocument onePage = PdfReader.Open(page, PdfDocumentOpenMode.Import))
        {
          document.AddPage(onePage.Pages[0]);
        }
      }

      document.Save(output);
      return output.ToArray();
    }
  }

  /// <summary>A white page with a few specks of dust and no text.</summary>
  public static byte[] Blank()
  {
    using (SKBitmap bitmap = new(Width, Height))
    {
      using (SKCanvas canvas = new(bitmap))
      using (SKPaint paint = new() { Color = SKColors.Gray })
      {
        canvas.Clear(SKColors.White);
        canvas.DrawCircle(300, 400, 2, paint);
        canvas.DrawCircle(1200, 1900, 3, paint);
        canvas.DrawCircle(800, 1100, 2, paint);
      }

      return Wrap(bitmap);
    }
  }

  private static byte[] Wrap(SKBitmap bitmap)
  {
    byte[] png;
    using (SKImage image = SKImage.FromBitmap(bitmap))
    using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
    {
      png = data.ToArray();
    }

    using (PdfDocument document = new())
    using (MemoryStream output = new())
    {
      PdfPage page = document.AddPage();
      // 200 DPI: points = pixels * 72 / 200.
      page.Width = XUnit.FromPoint(bitmap.Width * 72.0 / 200);
      page.Height = XUnit.FromPoint(bitmap.Height * 72.0 / 200);
      using (MemoryStream picture = new(png))
      using (XGraphics graphics = XGraphics.FromPdfPage(page))
      using (XImage image = XImage.FromStream(picture))
      {
        graphics.DrawImage(image, 0, 0, page.Width.Point, page.Height.Point);
      }

      document.Save(output);
      return output.ToArray();
    }
  }
}