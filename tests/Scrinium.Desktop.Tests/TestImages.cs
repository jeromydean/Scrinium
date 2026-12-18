using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Scrinium.Desktop.Tests;

/// <summary>Makes real, synthetic PNG images for tests. Needs the headless platform with Skia.</summary>
public static class TestImages
{
  /// <summary>Returns a PNG of the given size filled with one color.</summary>
  public static byte[] Png(Color color, int width, int height)
  {
    using (RenderTargetBitmap bitmap = new(new PixelSize(width, height)))
    {
      using (DrawingContext context = bitmap.CreateDrawingContext())
      {
        context.FillRectangle(new SolidColorBrush(color), new Rect(0, 0, width, height));
      }

      using (MemoryStream stream = new())
      {
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
      }
    }
  }
}