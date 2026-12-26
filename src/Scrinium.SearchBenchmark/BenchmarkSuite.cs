namespace Scrinium.SearchBenchmark;

/// <summary>What the tool compares.</summary>
public enum BenchmarkSuite
{
  /// <summary>The ACL filter, facets and request shapes on today's index (SEARCH-7 to POC-6).</summary>
  Acl,

  /// <summary>Today's index against one with an extra entry per bundle (SEARCH-24).</summary>
  Bundles,
}