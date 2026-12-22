namespace Scrinium.Desktop.Docking;

/// <summary>What a document tab's menu entry does (UI-19).</summary>
public enum TabMenuAction
{
  /// <summary>Moves the tab to the beside pane.</summary>
  MoveBeside,

  /// <summary>Moves the tab to the main pane.</summary>
  MoveToMainPane,

  /// <summary>Moves the tab into a window of its own.</summary>
  MoveToNewWindow,

  /// <summary>Moves the tab from a floating window back to the main pane.</summary>
  MoveToMainWindow,

  /// <summary>Closes the document.</summary>
  Close,

  /// <summary>Closes every other document; the search tab stays.</summary>
  CloseOthers,
}