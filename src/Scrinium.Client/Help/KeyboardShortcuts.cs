namespace Scrinium.Client.Help;

/// <summary>
/// The Help menu's keyboard shortcuts (HELP-1): every key the desktop app handles, by where it works. The one place
/// this wording lives; the desktop tests check each listed key against the code that handles it.
/// </summary>
public static class KeyboardShortcuts
{
  /// <summary>Every group, in the order shown.</summary>
  public static IReadOnlyList<KeyboardShortcutGroup> Groups { get; } =
  [
    new("Anywhere",
    [
      new("Ctrl+K", "Go to the search box"),
      new("Ctrl+Tab", "Next tab"),
      new("Ctrl+Shift+Tab", "Previous tab"),
      new("Ctrl+W or Ctrl+F4", "Close the document tab"),
      new("Esc", "Leave Processing, Admin or Preferences"),
    ]),
    new("Search",
    [
      new("Enter", "Search (in the search box)"),
      new("F1", "Search syntax (in the search box)"),
      new("F5", "Refresh the results"),
      new("Enter", "Open the selected result"),
      new("Ctrl+Enter or middle click", "Open the result beside the search"),
      new("Esc", "Close the filters when they lie over the results, then the preview"),
      new("Space, Shift+Space", "Select the result, select the range from the last selected"),
    ]),
    new("Document",
    [
      new("Left, Page Up", "Previous page"),
      new("Right, Page Down", "Next page"),
      new("Home, End", "First page, last page"),
      new("Ctrl+F", "Find in the document"),
      new("F3, Shift+F3", "Next match, previous match"),
      new("Enter, Shift+Enter", "Next match, previous match (in the find box)"),
      new("Ctrl+Plus, Ctrl+Minus", "Zoom in, zoom out"),
      new("Ctrl+mouse wheel", "Zoom"),
      new("Ctrl+0", "Actual size"),
      new("Esc", "Close the open Pages or Details panel, then back to the search"),
      new("F2", "Edit the title (in the inspector)"),
      new("Enter, Esc", "Save the title, cancel (while editing it)"),
    ]),
  ];
}