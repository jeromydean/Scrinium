namespace Scrinium.Core.Search;

/// <summary>What asking to cancel a search index rebuild did (ADMIN-1).</summary>
public enum SearchIndexCancelResult
{
  /// <summary>No rebuild has that id.</summary>
  NotFound = 0,

  /// <summary>The rebuild had already ended.</summary>
  NotActive = 1,

  /// <summary>No Worker had started it: it is cancelled now.</summary>
  Cancelled = 2,

  /// <summary>A Worker runs it: it deletes the new index and marks it cancelled at its next batch.</summary>
  CancelRequested = 3,
}