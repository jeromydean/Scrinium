namespace Scrinium.Client.ViewModels;

/// <summary>Where an opened or moved document's tab goes (UI-19). The desktop app's dock carries it out.</summary>
public enum DocumentPlacement
{
  /// <summary>The pane of the active tab in the main window, else the main pane: a plain Open.</summary>
  Active,

  /// <summary>The main pane, the one that holds the search tab (the tab menu's Move to the main pane or Move to main window).</summary>
  Main,

  /// <summary>The beside pane, right of the main pane, created when there is none (Open beside, Move beside).</summary>
  Beside,

  /// <summary>A floating window of its own (New window, Move to new window).</summary>
  NewWindow,
}