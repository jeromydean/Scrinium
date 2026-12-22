namespace Scrinium.Client.Api;

/// <summary>One page of search results, as <c>GET /api/search</c> returns it.</summary>
/// <param name="Total">How many bundles match in all (one hit per bundle).</param>
/// <param name="Offset">The index of the first hit on this page.</param>
/// <param name="Limit">The page size that was asked for.</param>
/// <param name="Hits">The hits on this page.</param>
/// <param name="MatchingPageTotal">How many pages (not bundles) match in all, or <c>null</c> when the server didn't count them.</param>
/// <param name="MatchingPageTotalIsLowerBound"><c>true</c> when at least <paramref name="MatchingPageTotal"/> pages match (counting stopped).</param>
/// <param name="TookMs">How long the search took on the server, in milliseconds.</param>
public sealed record SearchPage(
  long Total,
  int Offset,
  int Limit,
  IReadOnlyList<SearchHit> Hits,
  long? MatchingPageTotal = null,
  bool MatchingPageTotalIsLowerBound = false,
  long TookMs = 0);