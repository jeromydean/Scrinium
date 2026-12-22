namespace Scrinium.Desktop.Docking;

/// <summary>
/// The entries of a document tab's menu (UI-19): moving it beside or back to the main pane, into a
/// window of its own or back to the main window, Close, and Close others.
/// </summary>
public static class TabMenuEntries
{
  /// <summary>Returns the entries for a tab.</summary>
  /// <param name="location">Where the tab is.</param>
  /// <param name="documentCount">How many documents are open (Close others needs another one).</param>
  public static IReadOnlyList<TabMenuEntry> For(TabLocation location, int documentCount) =>
  [
    location == TabLocation.BesidePane
      ? new TabMenuEntry(TabMenuAction.MoveToMainPane, "Move to the main pane")
      : new TabMenuEntry(TabMenuAction.MoveBeside, "Move beside"),
    location == TabLocation.FloatingWindow
      ? new TabMenuEntry(TabMenuAction.MoveToMainWindow, "Move to main window")
      : new TabMenuEntry(TabMenuAction.MoveToNewWindow, "Move to new window"),
    new TabMenuEntry(TabMenuAction.Close, "Close"),
    new TabMenuEntry(TabMenuAction.CloseOthers, "Close others", documentCount > 1),
  ];
}