namespace Scrinium.Desktop.Docking;

/// <summary>Where a document tab is (UI-19), which decides its tab menu's entries.</summary>
public enum TabLocation
{
  /// <summary>The main pane, the one that holds the search tab.</summary>
  MainPane,

  /// <summary>The beside pane, or another pane of the main window.</summary>
  BesidePane,

  /// <summary>A floating window.</summary>
  FloatingWindow,
}