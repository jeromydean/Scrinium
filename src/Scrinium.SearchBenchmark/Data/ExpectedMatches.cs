namespace Scrinium.SearchBenchmark.Data;

/// <summary>What the generator says one query finds, before access rights.</summary>
/// <param name="Bundles">The bundles that match as a whole, in index order (SEARCH-24).</param>
/// <param name="PageBundles">The bundles with one page that matches alone, in index order (today).</param>
/// <param name="TogetherBundles">The bundles with every required word on one page.</param>
/// <param name="MatchingPages">Per bundle with any, how many pages hold a required word (or the phrase).</param>
public sealed record ExpectedMatches(
  IReadOnlyList<int> Bundles,
  IReadOnlyList<int> PageBundles,
  IReadOnlySet<int> TogetherBundles,
  IReadOnlyDictionary<int, int> MatchingPages);