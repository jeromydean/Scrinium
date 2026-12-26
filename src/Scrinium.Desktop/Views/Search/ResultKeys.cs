using Avalonia.Input;

namespace Scrinium.Desktop.Views.Search;

/// <summary>Maps keys to what they do while a result has the focus, in the list, the table and the grid (UI-26, UI-31).</summary>
public static class ResultKeys
{
  /// <summary>Returns the action of a key with its modifiers.</summary>
  public static ResultKeyAction FromKey(Key key, KeyModifiers modifiers) => (key, modifiers) switch
  {
    (Key.Enter, KeyModifiers.Control) => ResultKeyAction.OpenBeside,
    (Key.Enter, KeyModifiers.Shift) => ResultKeyAction.OpenInNewWindow,
    (Key.Enter, _) => ResultKeyAction.Open,
    (Key.Space, KeyModifiers.None) => ResultKeyAction.Tick,
    (Key.Space, KeyModifiers.Shift) => ResultKeyAction.TickRange,
    (Key.A, KeyModifiers.Control) => ResultKeyAction.TickAll,
    (Key.A, KeyModifiers.Control | KeyModifiers.Shift) => ResultKeyAction.ClearTicks,
    (Key.T, KeyModifiers.None) => ResultKeyAction.Tag,
    (Key.T, KeyModifiers.Shift) => ResultKeyAction.AddLastTag,
    (Key.Y, KeyModifiers.None) => ResultKeyAction.SetType,
    (Key.S, KeyModifiers.None) => ResultKeyAction.SetStatus,
    (Key.Z, KeyModifiers.Control) => ResultKeyAction.Undo,
    (Key.Escape, _) => ResultKeyAction.Dismiss,
    _ => ResultKeyAction.None,
  };
}