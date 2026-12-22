using Avalonia.Input;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// Maps keys to viewer actions: Left/PageUp previous, Right/PageDown next, Home first, End last,
/// Escape back to the search tab; F3 and Shift+F3 the next and previous matching page, Ctrl+F the
/// find box, Ctrl+plus, Ctrl+minus and Ctrl+0 zoom (UI-18). The same keys work whether Avalonia or
/// the web page has the focus. Ctrl+A and Ctrl+C are not viewer keys: they select and copy the
/// page's text (VIEW-2).
/// </summary>
public static class ViewerKeys
{
  /// <summary>Returns the action of an Avalonia key with its modifiers.</summary>
  public static ViewerKeyAction FromKey(Key key, KeyModifiers modifiers = KeyModifiers.None) => modifiers switch
  {
    KeyModifiers.None => key switch
    {
      Key.Left or Key.PageUp => ViewerKeyAction.Previous,
      Key.Right or Key.PageDown => ViewerKeyAction.Next,
      Key.Home => ViewerKeyAction.First,
      Key.End => ViewerKeyAction.Last,
      Key.Escape => ViewerKeyAction.BackToSearch,
      Key.F3 => ViewerKeyAction.FindNext,
      _ => ViewerKeyAction.None,
    },
    KeyModifiers.Shift => key == Key.F3 ? ViewerKeyAction.FindPrevious : ViewerKeyAction.None,
    KeyModifiers.Control => key switch
    {
      Key.OemPlus or Key.Add => ViewerKeyAction.ZoomIn,
      Key.OemMinus or Key.Subtract => ViewerKeyAction.ZoomOut,
      Key.D0 or Key.NumPad0 => ViewerKeyAction.ResetZoom,
      Key.F => ViewerKeyAction.FocusFind,
      _ => ViewerKeyAction.None,
    },
    // Ctrl+Shift+= is Ctrl++ on many keyboards.
    KeyModifiers.Control | KeyModifiers.Shift => key == Key.OemPlus ? ViewerKeyAction.ZoomIn : ViewerKeyAction.None,
    _ => ViewerKeyAction.None,
  };

  /// <summary>
  /// Returns the action of a key the web page forwarded: a DOM <c>KeyboardEvent.key</c> value, or one
  /// of <c>viewer.js</c>'s names for a combination (<c>Shift+F3</c>, <c>Control+Plus</c>,
  /// <c>Control+Minus</c>, <c>Control+0</c>, <c>Control+F</c>, <c>Control+WheelUp</c>, <c>Control+WheelDown</c>).
  /// </summary>
  public static ViewerKeyAction FromBrowserKey(string? key) => key switch
  {
    "ArrowLeft" or "PageUp" => ViewerKeyAction.Previous,
    "ArrowRight" or "PageDown" => ViewerKeyAction.Next,
    "Home" => ViewerKeyAction.First,
    "End" => ViewerKeyAction.Last,
    "Escape" => ViewerKeyAction.BackToSearch,
    "F3" => ViewerKeyAction.FindNext,
    "Shift+F3" => ViewerKeyAction.FindPrevious,
    "Control+Plus" or "Control+WheelUp" => ViewerKeyAction.ZoomIn,
    "Control+Minus" or "Control+WheelDown" => ViewerKeyAction.ZoomOut,
    "Control+0" => ViewerKeyAction.ResetZoom,
    "Control+F" => ViewerKeyAction.FocusFind,
    _ => ViewerKeyAction.None,
  };
}