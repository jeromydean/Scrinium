using System.Globalization;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>The system mouse as a person uses it, on controls of the real windows, and where those are on the screen (DOCK-1, UI-38).</summary>
public static class RealInput
{
  /// <summary>A left click at <paramref name="point"/> (screen pixels), slow enough for the app to follow.</summary>
  [SupportedOSPlatform("windows")]
  public static async Task ClickAsync(PixelPoint point)
  {
    NativeDesktop.MoveMouse(point);
    await Task.Delay(300);
    NativeDesktop.LeftButton(true);
    await Task.Delay(100);
    NativeDesktop.LeftButton(false);
    await Task.Delay(500);
  }

  /// <summary>
  /// The drag the docking spike used: a click first (Dock activates the tab), then press, move in steps, release. A step
  /// given as <paramref name="whileHeld"/> runs before the release.
  /// </summary>
  [SupportedOSPlatform("windows")]
  public static async Task DragAsync(PixelPoint from, PixelPoint to, Func<Task>? whileHeld = null)
  {
    await ClickAsync(from);
    NativeDesktop.LeftButton(true);
    await Task.Delay(300);
    foreach (PixelPoint point in DragPoints.Path(from, to, 60))
    {
      NativeDesktop.MoveMouse(point);
      await Task.Delay(40);
    }

    await Task.Delay(800);
    if (whileHeld is not null)
    {
      await whileHeld();
    }

    NativeDesktop.LeftButton(false);
    await Task.Delay(300);
  }

  /// <summary>The middle of the control, in screen pixels.</summary>
  /// <exception cref="LiveCheckFailedException">The control is in no window.</exception>
  public static PixelPoint Center(Control control) => DragPoints.Center(ScreenRect(control));

  /// <summary>Where the control is on the screen, in pixels.</summary>
  /// <exception cref="LiveCheckFailedException">The control is in no window.</exception>
  public static PixelRect ScreenRect(Control control)
  {
    ArgumentNullException.ThrowIfNull(control);
    double scaling = TopLevel.GetTopLevel(control)?.RenderScaling ?? throw new LiveCheckFailedException($"{control.Name ?? control.GetType().Name} is not in a window.");
    return new PixelRect(control.PointToScreen(default), PixelSize.FromSize(control.Bounds.Size, scaling));
  }

  /// <summary>Where the window's content is on the screen, in pixels.</summary>
  public static PixelRect WindowRect(Window window)
  {
    ArgumentNullException.ThrowIfNull(window);
    return new PixelRect(window.PointToScreen(default), PixelSize.FromSize(window.ClientSize, window.RenderScaling));
  }

  /// <summary>Saves what the screen shows of <paramref name="window"/>, web views and popups included, as <c>&lt;name&gt;.png</c>.</summary>
  [SupportedOSPlatform("windows")]
  public static void SaveCapture(LiveSession session, Window window, string name)
  {
    ArgumentNullException.ThrowIfNull(session);
    PixelRect area = WindowRect(window);
    Directory.CreateDirectory(session.OutputDirectory);
    string path = Path.GetFullPath(Path.Combine(session.OutputDirectory, string.Format(CultureInfo.InvariantCulture, "{0}.png", name)));
    ScreenPixels.SavePng(NativeDesktop.CaptureScreen(area), area.Size, path);
    session.Note("Screen capture: " + path);
  }
}