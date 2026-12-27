namespace Scrinium.Client.Api;

/// <summary>One page of search results, as <c>GET /api/search</c> returns it.</summary>
/// <param name="Total">How many bundles match in all (one hit per bundle).</param>
/// <param name="Offset">The index of the first hit on this page.</param>
/// <param name="Limit">The page size that was asked for.</param>
/// <param name="Hits">The hits on this page.</param>
/// <param name="TookMs">How long the search took inside the search index, in milliseconds.</param>
/// <param name="IndexRoundTripMs">How long the server waited for the search index, in milliseconds; <c>null</c> when it wasn't asked.</param>
/// <param name="ServerMs">How long the server handled the search, in milliseconds.</param>
public sealed record SearchPage(
  long Total,
  int Offset,
  int Limit,
  IReadOnlyList<SearchHit> Hits,
  long TookMs = 0,
  long? IndexRoundTripMs = null,
  long? ServerMs = null);