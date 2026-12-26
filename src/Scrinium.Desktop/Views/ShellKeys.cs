using Avalonia.Input;

namespace Scrinium.Desktop.Views;

/// <summary>
/// Maps keys to what they do anywhere in the app (UI-31), wherever the focus is: Ctrl+1 to Ctrl+5 the rail's screens,
/// Ctrl+comma Preferences, Ctrl+U upload, Ctrl+/ the shortcuts, and with Ctrl+Shift the search screen's filters and views.
/// </summary>
public static class ShellKeys
{
  /// <summary>Returns the action of a key with its modifiers.</summary>
  public static ShellAction FromKey(Key key, KeyModifiers modifiers) => modifiers switch
  {
    KeyModifiers.Control => key switch
    {
      Key.D1 or Key.NumPad1 => ShellAction.Home,
      Key.D2 or Key.NumPad2 => ShellAction.Search,
      Key.D3 or Key.NumPad3 => ShellAction.OpenDocuments,
      Key.D4 or Key.NumPad4 => ShellAction.Processing,
      Key.D5 or Key.NumPad5 => ShellAction.Admin,
      Key.OemComma => ShellAction.Preferences,
      Key.U => ShellAction.Upload,
      Key.OemQuestion or Key.Divide => ShellAction.Shortcuts,
      _ => ShellAction.None,
    },
    KeyModifiers.Control | KeyModifiers.Shift => key switch
    {
      Key.F => ShellAction.Filters,
      Key.D1 => ShellAction.ListView,
      Key.D2 => ShellAction.TableView,
      Key.D3 => ShellAction.GridView,
      Key.X => ShellAction.ClearFilters,
      _ => ShellAction.None,
    },
    _ => ShellAction.None,
  };

  /// <summary>
  /// Returns the key press behind a name <c>viewer.js</c> sends for one of the app's keys pressed in the web page (e.g.
  /// <c>Control+Shift+F</c>), or <c>null</c>. The window then handles it like a press outside the page.
  /// </summary>
  /// <param name="name">The name sent.</param>
  public static KeyGesture? FromBrowserKey(string? name) => name switch
  {
    "Control+1" => new KeyGesture(Key.D1, KeyModifiers.Control),
    "Control+2" => new KeyGesture(Key.D2, KeyModifiers.Control),
    "Control+3" => new KeyGesture(Key.D3, KeyModifiers.Control),
    "Control+4" => new KeyGesture(Key.D4, KeyModifiers.Control),
    "Control+5" => new KeyGesture(Key.D5, KeyModifiers.Control),
    "Control+Comma" => new KeyGesture(Key.OemComma, KeyModifiers.Control),
    "Control+U" => new KeyGesture(Key.U, KeyModifiers.Control),
    "Control+Slash" => new KeyGesture(Key.OemQuestion, KeyModifiers.Control),
    "Control+K" => new KeyGesture(Key.K, KeyModifiers.Control),
    "Control+W" => new KeyGesture(Key.W, KeyModifiers.Control),
    "Control+F4" => new KeyGesture(Key.F4, KeyModifiers.Control),
    "Control+Tab" => new KeyGesture(Key.Tab, KeyModifiers.Control),
    "Control+Shift+Tab" => new KeyGesture(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift),
    "Control+Shift+F" => new KeyGesture(Key.F, KeyModifiers.Control | KeyModifiers.Shift),
    _ => null,
  };
}