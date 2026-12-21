namespace Scrinium.SearchBenchmark.Queries;

/// <summary>Users grouped by the share of bundles they may see.</summary>
public enum UserProfile
{
  /// <summary>At most 0.5% (and more than none).</summary>
  Narrow,

  /// <summary>About 5% (2.5% to 10%).</summary>
  Medium,

  /// <summary>About 50% (30% to 70%).</summary>
  Broad,

  /// <summary>Every bundle (an admin-like role).</summary>
  Everything,
}