using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>Reads pixels of decoded images, so checks can tell what a thumbnail shows.</summary>
public static class PixelProbe
{
  /// <summary>Returns the colour of the pixel in the middle of <paramref name="bitmap"/>.</summary>
  /// <exception cref="NotSupportedException">The bitmap is not 32-bit BGRA or RGBA.</exception>
  public static (byte Red, byte Green, byte Blue, byte Alpha) CenterColor(Bitmap bitmap)
  {
    ArgumentNullException.ThrowIfNull(bitmap);
    PixelFormat? format = bitmap.Format;
    bool bgra = format == PixelFormat.Bgra8888;
    if (!bgra && format != PixelFormat.Rgba8888)
    {
      throw new NotSupportedException($"Pixel format {format} is not supported.");
    }

    PixelSize size = bitmap.PixelSize;
    int stride = size.Width * 4;
    byte[] row = new byte[stride];
    GCHandle handle = GCHandle.Alloc(row, GCHandleType.Pinned);
    try
    {
      bitmap.CopyPixels(new PixelRect(0, size.Height / 2, size.Width, 1), handle.AddrOfPinnedObject(), row.Length, stride);
    }
    finally
    {
      handle.Free();
    }

    int i = size.Width / 2 * 4;
    return bgra ? (row[i + 2], row[i + 1], row[i], row[i + 3]) : (row[i], row[i + 1], row[i + 2], row[i + 3]);
  }
}