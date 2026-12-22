using Avalonia.Input;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// Maps keys to viewer actions: Left/PageUp previous, Right/PageDown next, Home first, End last,
/// Escape back to the search tab. The same keys work whether Avalonia or the web page has the focus.
/// </summary>
public static class ViewerKeys
{
  /// <summary>Returns the action of an Avalonia key.</summary>
  public static ViewerKeyAction FromKey(Key key) => key switch
  {
    Key.Left or Key.PageUp => ViewerKeyAction.Previous,
    Key.Right or Key.PageDown => ViewerKeyAction.Next,
    Key.Home => ViewerKeyAction.First,
    Key.End => ViewerKeyAction.Last,
    Key.Escape => ViewerKeyAction.BackToSearch,
    _ => ViewerKeyAction.None,
  };

  /// <summary>Returns the action of a key the web page forwarded (a DOM <c>KeyboardEvent.key</c> value).</summary>
  public static ViewerKeyAction FromBrowserKey(string? key) => key switch
  {
    "ArrowLeft" or "PageUp" => ViewerKeyAction.Previous,
    "ArrowRight" or "PageDown" => ViewerKeyAction.Next,
    "Home" => ViewerKeyAction.First,
    "End" => ViewerKeyAction.Last,
    "Escape" => ViewerKeyAction.BackToSearch,
    _ => ViewerKeyAction.None,
  };
}