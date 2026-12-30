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
      new("Ctrl+1, Ctrl+2, Ctrl+3", "Home, Search, Open documents"),
      new("Ctrl+4, Ctrl+5", "Processing, Admin"),
      new("Ctrl+comma", "Preferences"),
      new("Ctrl+U", "Upload files"),
      new("Ctrl+/", "Keyboard shortcuts"),
      new("Esc", "Leave Processing, Admin or Preferences"),
    ]),
    new("Search",
    [
      new("Enter", "Search (in the search box)"),
      new("Down", "Go to the results (in the search box)"),
      new("F1", "Search syntax (in the search box)"),
      new("F5", "Refresh the results"),
      new("Ctrl+Shift+F", "Open or close the filters"),
      new("Ctrl+Shift+X", "Clear all filters"),
      new("Minus", "Leave the focused filter option out, or stop leaving it out"),
      new("Ctrl+Shift+1, 2, 3", "Show the results as a list, table or grid"),
      new("Esc", "Close the filters when they lie over the results, then the preview"),
    ]),
    new("Results",
    [
      new("Enter", "Open the selected result"),
      new("Ctrl+Enter or middle click", "Open the result beside the search"),
      new("Shift+Enter", "Open the result in a new window"),
      new("Space, Shift+Space", "Select the result, select the range from the last selected"),
      new("Ctrl+A, Ctrl+Shift+A", "Select the loaded results (up to 100), clear the selection"),
      new("T", "Tag the selected results, or the focused one"),
      new("Shift+T", "Add the last used tag again"),
      new("Y", "Set the type of the selected results, or the focused one"),
      new("S", "Set the status of the selected results, or the focused one"),
      new("Ctrl+Z", "Undo the last tag, type or other change"),
    ]),
    new("Document",
    [
      new("Left, Page Up", "Previous page"),
      new("Right, Page Down", "Next page"),
      new("Home, End", "First page, last page"),
      new("Ctrl+G", "Go to a page by its number"),
      new("T, Y, S", "Tag the document, set its type, set its status"),
      new("R", "Rotate a quarter turn"),
      new("F6, F7", "Show or hide Pages, Details"),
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