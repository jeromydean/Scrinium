namespace Scrinium.API.Endpoints;

/// <summary>One page of search results, one hit per bundle.</summary>
/// <param name="Total">How many bundles match in all, across every page.</param>
/// <param name="Offset">How many hits were skipped before this page.</param>
/// <param name="Limit">The most hits this page could hold.</param>
/// <param name="Hits">The hits of this page, in result order.</param>
/// <param name="TookMs">How long the search took on the server's search index, in milliseconds.</param>
/// <param name="IndexRoundTripMs">How long the API waited for the index, network included, in milliseconds; <c>null</c> when it wasn't asked.</param>
/// <param name="ServerMs">How long the API handled the search, in milliseconds, without the sign-in checks before it and sending the answer.</param>
public sealed record SearchResponse(
  long Total,
  int Offset,
  int Limit,
  IReadOnlyList<SearchHitResponse> Hits,
  long TookMs,
  long? IndexRoundTripMs,
  long ServerMs);