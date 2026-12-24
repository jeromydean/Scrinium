namespace Scrinium.Core.Search;

/// <summary>How a measured search call ended (ADMIN-4). Cancelled calls aren't recorded at all.</summary>
public enum SearchOutcome
{
  /// <summary>It answered.</summary>
  Succeeded,

  /// <summary>It failed; its time is left out of every total.</summary>
  Failed,
}