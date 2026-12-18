namespace Scrinium.Desktop.Viewer;

/// <summary>What a key does while the page viewer is open.</summary>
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

  /// <summary>Close the viewer.</summary>
  Close,
}