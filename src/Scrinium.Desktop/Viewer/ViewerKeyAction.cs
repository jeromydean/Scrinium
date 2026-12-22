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
}