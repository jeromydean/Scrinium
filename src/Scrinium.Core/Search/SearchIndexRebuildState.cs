namespace Scrinium.Core.Search;

/// <summary>Where a search index rebuild is (ADMIN-1).</summary>
public enum SearchIndexRebuildState
{
  /// <summary>An admin asked for it; no Worker has created the new index yet.</summary>
  Requested = 0,

  /// <summary>The new index exists; the Worker copies every bundle into it while live changes go to both indexes.</summary>
  Building = 1,

  /// <summary>Copied: replicas and refresh are restored and the alias is about to move.</summary>
  Finishing = 2,

  /// <summary>The alias points at the new index and the old one is deleted.</summary>
  Done = 3,

  /// <summary>It stopped with an error; the new index is deleted and the live one untouched.</summary>
  Failed = 4,

  /// <summary>An admin cancelled it; the new index is deleted.</summary>
  Cancelled = 5,
}