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
}