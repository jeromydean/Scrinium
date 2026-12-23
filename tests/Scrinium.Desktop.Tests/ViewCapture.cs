using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;

namespace Scrinium.Desktop.Tests;

/// <summary>Saves rendered frames of headless windows (and popups) for people (and agents) to look at.</summary>
public static class ViewCapture
{
  /// <summary>
  /// Renders <paramref name="window"/> (a window, or a popup's own top level) and writes it to <c>screenshots/&lt;name&gt;.png</c> in the
  /// test output directory.
  /// </summary>
  /// <returns>The full path of the PNG.</returns>
  /// <exception cref="InvalidOperationException">No frame could be rendered.</exception>
  public static string SavePng(TopLevel window, string name)
  {
    ArgumentNullException.ThrowIfNull(window);
    ArgumentException.ThrowIfNullOrWhiteSpace(name);

    using (WriteableBitmap frame = window.CaptureRenderedFrame()
      ?? throw new InvalidOperationException("It rendered no frame."))
    {
      string directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
      Directory.CreateDirectory(directory);
      string path = Path.Combine(directory, name + ".png");
      frame.Save(path, PngBitmapEncoderOptions.Default);
      return path;
    }
  }
}