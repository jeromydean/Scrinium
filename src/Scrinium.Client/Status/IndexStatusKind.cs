namespace Scrinium.Client.Status;

/// <summary>What the status bar says about the search index (UI-29).</summary>
public enum IndexStatusKind
{
  /// <summary>Not known: signed out, the API can't be reached, or no answer yet. Nothing is shown.</summary>
  Unknown,

  /// <summary>Every change has reached the index.</summary>
  UpToDate,

  /// <summary>Changes are waiting for the index.</summary>
  Indexing,

  /// <summary>Nothing waits, but some changes could not be indexed.</summary>
  Failed,
}