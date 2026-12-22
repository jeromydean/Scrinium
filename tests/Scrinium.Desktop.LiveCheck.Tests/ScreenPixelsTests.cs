using Avalonia;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class ScreenPixelsTests
{
  [Fact]
  public void DarkPixels_WhitePage_IsZero()
  {
    byte[] capture = Capture(4, 3, white: true);

    Assert.Equal(0, ScreenPixels.DarkPixels(capture, 4, new PixelRect(0, 0, 4, 3)));
  }

  [Fact]
  public void DarkPixels_TextInsideAndOutsideTheRegion_CountsOnlyInside()
  {
    byte[] capture = Capture(4, 3, white: true);
    SetPixel(capture, 4, 1, 1, 20, 20, 20);
    SetPixel(capture, 4, 2, 1, 0, 0, 0);
    SetPixel(capture, 4, 3, 2, 0, 0, 0);

    Assert.Equal(2, ScreenPixels.DarkPixels(capture, 4, new PixelRect(0, 0, 3, 2)));
  }

  [Fact]
  public void DarkPixels_MidGray_IsNotDark()
  {
    byte[] capture = Capture(1, 1, white: true);
    SetPixel(capture, 1, 0, 0, 128, 128, 128);

    Assert.Equal(0, ScreenPixels.DarkPixels(capture, 1, new PixelRect(0, 0, 1, 1)));
  }

  [Fact]
  public void DarkPixels_RegionLargerThanTheCapture_IsClipped()
  {
    byte[] capture = Capture(2, 2, white: false);

    Assert.Equal(4, ScreenPixels.DarkPixels(capture, 2, new PixelRect(-5, -5, 50, 50)));
  }

  [Fact]
  public void DarkPixels_PartialRow_Throws()
  {
    Assert.Throws<ArgumentException>(() => ScreenPixels.DarkPixels(new byte[12], 2, new PixelRect(0, 0, 2, 1)));
  }

  private static byte[] Capture(int width, int height, bool white)
  {
    byte[] bgra = new byte[width * height * 4];
    if (white)
    {
      Array.Fill<byte>(bgra, 255);
    }

    return bgra;
  }

  private static void SetPixel(byte[] bgra, int width, int x, int y, byte red, byte green, byte blue)
  {
    int i = ((y * width) + x) * 4;
    bgra[i] = blue;
    bgra[i + 1] = green;
    bgra[i + 2] = red;
  }
}