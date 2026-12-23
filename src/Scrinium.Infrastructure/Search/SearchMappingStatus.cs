namespace Scrinium.Infrastructure.Search;

/// <summary>Whether the live search index's mapping matches the code (ADMIN-1).</summary>
public enum SearchMappingStatus
{
  /// <summary>Not checked yet, or OpenSearch didn't answer.</summary>
  Unknown = 0,

  /// <summary>Every field matches (missing ones were added).</summary>
  UpToDate = 1,

  /// <summary>A field differs: only a rebuild fixes it, and writes to the live index are held back.</summary>
  OutOfDate = 2,
}