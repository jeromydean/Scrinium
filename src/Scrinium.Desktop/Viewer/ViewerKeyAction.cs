namespace Scrinium.Desktop.Viewer;

/// <summary>What a key does in an open document.</summary>
public enum ViewerKeyAction
{
  /// <summary>The key does nothing in the viewer.</summary>
  None,

  /// <summary>Show the previous page.</summary>
  Previous,

  /// <summary>Show the next page.</summary>
  Next,

  /// <summary>Show the first page.</summary>
  First,

  /// <summary>Show the last page.</summary>
  Last,

  /// <summary>Go back to the search tab; the document stays open (DOCK-1).</summary>
  BackToSearch,

  /// <summary>Go to the next matching page (UI-18).</summary>
  FindNext,

  /// <summary>Go to the previous matching page.</summary>
  FindPrevious,

  /// <summary>Put the keyboard focus in the find box.</summary>
  FocusFind,

  /// <summary>Zoom in one level.</summary>
  ZoomIn,

  /// <summary>Zoom out one level.</summary>
  ZoomOut,

  /// <summary>Back to Fit width.</summary>
  ResetZoom,

  /// <summary>Rotate a quarter turn (UI-31).</summary>
  Rotate,

  /// <summary>Put the keyboard focus in the page box (UI-31).</summary>
  FocusPageBox,

  /// <summary>Show or hide the page strip (UI-31).</summary>
  TogglePages,

  /// <summary>Show or hide Details (UI-31).</summary>
  ToggleDetails,

  /// <summary>Tag the document (UI-31).</summary>
  Tag,

  /// <summary>Set the document's type (UI-31).</summary>
  SetType,

  /// <summary>Set the document's status (WORK-1).</summary>
  SetStatus,
}