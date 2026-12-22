using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>Reads and saves screen captures (32-bit BGRA rows from the top) for the real-window check (DOCK-1).</summary>
public static class ScreenPixels
{
  /// <summary>
  /// How many pixels of <paramref name="region"/> are dark (luma below 96), e.g. a page's text. A
  /// blank or unloaded page has none.
  /// </summary>
  /// <param name="bgra">The capture.</param>
  /// <param name="width">The capture's width in pixels.</param>
  /// <param name="region">The part to count, in the capture's pixels; clipped to the capture.</param>
  /// <exception cref="ArgumentException">The capture's length is not a whole number of rows of <paramref name="width"/>.</exception>
  public static int DarkPixels(ReadOnlySpan<byte> bgra, int width, PixelRect region)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
    if (bgra.Length % (width * 4) != 0)
    {
      throw new ArgumentException("The capture is not a whole number of rows.", nameof(bgra));
    }

    int height = bgra.Length / (width * 4);
    PixelRect clipped = region.Intersect(new PixelRect(0, 0, width, height));
    int dark = 0;
    for (int y = clipped.Y; y < clipped.Bottom; y++)
    {
      for (int x = clipped.X; x < clipped.Right; x++)
      {
        int i = ((y * width) + x) * 4;
        int luma = ((bgra[i + 2] * 299) + (bgra[i + 1] * 587) + (bgra[i] * 114)) / 1000;
        if (luma < 96)
        {
          dark++;
        }
      }
    }

    return dark;
  }

  /// <summary>Writes the capture to <paramref name="path"/> as a PNG.</summary>
  public static void SavePng(byte[] bgra, PixelSize size, string path)
  {
    ArgumentNullException.ThrowIfNull(bgra);
    ArgumentException.ThrowIfNullOrWhiteSpace(path);
    using (WriteableBitmap bitmap = new(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque))
    {
      using (ILockedFramebuffer frame = bitmap.Lock())
      {
        for (int y = 0; y < size.Height; y++)
        {
          Marshal.Copy(bgra, y * size.Width * 4, frame.Address + (y * frame.RowBytes), size.Width * 4);
        }
      }

      bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
  }
}