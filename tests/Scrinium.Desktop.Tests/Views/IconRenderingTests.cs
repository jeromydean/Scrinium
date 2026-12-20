using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Scrinium.Desktop.Tests.Views;

/// <summary>
/// The app's styles must include MaterialIconStyles: without them a MaterialIcon has no template and
/// draws nothing, and no build error says so.
/// </summary>
public sealed class IconRenderingTests
{
  [AvaloniaFact]
  public void MaterialIcon_InTheApp_DrawsItsPath()
  {
    MaterialIcon icon = new() { Kind = MaterialIconKind.Magnify, Width = 64, Height = 64, Foreground = Brushes.Black };
    Window window = new() { Width = 64, Height = 64, Background = Brushes.White, Content = icon };
    window.Show();
    try
    {
      Dispatcher.UIThread.RunJobs();

      using (WriteableBitmap frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame."))
      {
        Assert.True(DarkPixels(frame) > 100, "The icon drew (almost) nothing.");
      }
    }
    finally
    {
      window.Close();
    }
  }

  private static int DarkPixels(WriteableBitmap frame)
  {
    using (ILockedFramebuffer buffer = frame.Lock())
    {
      byte[] row = new byte[buffer.RowBytes];
      int dark = 0;
      for (int y = 0; y < buffer.Size.Height; y++)
      {
        System.Runtime.InteropServices.Marshal.Copy(buffer.Address + (y * buffer.RowBytes), row, 0, buffer.RowBytes);
        for (int x = 0; x < buffer.Size.Width; x++)
        {
          // BGRA or RGBA: all three color bytes are dark for black.
          if (row[x * 4] < 100 && row[(x * 4) + 1] < 100 && row[(x * 4) + 2] < 100)
          {
            dark++;
          }
        }
      }

      return dark;
    }
  }
}