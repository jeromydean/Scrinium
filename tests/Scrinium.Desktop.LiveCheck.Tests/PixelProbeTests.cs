using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class PixelProbeTests
{
  [AvaloniaFact]
  public void CenterColor_ImageWithAMiddleBand_ReadsTheMiddle()
  {
    using (RenderTargetBitmap bitmap = new(new PixelSize(30, 40)))
    {
      using (DrawingContext context = bitmap.CreateDrawingContext())
      {
        context.FillRectangle(Brushes.Black, new Rect(0, 0, 30, 40));
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(173, 216, 230)), new Rect(10, 15, 10, 10));
      }

      Assert.Equal((173, 216, 230, 255), Read(bitmap));
    }
  }

  [AvaloniaFact]
  public void CenterColor_TransparentImage_HasAlphaZero()
  {
    using (RenderTargetBitmap bitmap = new(new PixelSize(4, 4)))
    {
      Assert.Equal(0, PixelProbe.CenterColor(bitmap).Alpha);
    }
  }

  [AvaloniaFact]
  public void CenterColor_Null_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => PixelProbe.CenterColor(null!)); // null! tests the guard.
  }

  private static (int, int, int, int) Read(Bitmap bitmap)
  {
    (byte red, byte green, byte blue, byte alpha) = PixelProbe.CenterColor(bitmap);
    return (red, green, blue, alpha);
  }
}