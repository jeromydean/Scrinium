using PdfSharp.Drawing;
using PdfSharp.Pdf;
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

  /// <summary>A page with <paramref name="lines"/> drawn in black on white, turned clockwise by <paramref name="rotation"/> degrees (0, 90, 180 or 270).</summary>
  public static byte[] Page(IReadOnlyList<string> lines, int rotation = 0)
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
        canvas.RotateDegrees(rotation);
        canvas.Translate(-Width / 2f, -Height / 2f);
        float y = 200;
        foreach (string line in lines)
        {
          canvas.DrawText(line, 160, y, font, paint);
          y += LineHeight;
        }
      }

      return Wrap(bitmap);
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