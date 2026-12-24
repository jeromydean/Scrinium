namespace Scrinium.Core.Search;

/// <summary>One group's calls (searches or filter counts) in a bucket, per layer (ADMIN-4; the layers are explained on <see cref="SearchActivity"/>).</summary>
/// <param name="Requests">The whole API requests.</param>
/// <param name="OpenSearch">The OpenSearch round trips.</param>
/// <param name="TookTotalMs">OpenSearch's own <c>took</c> of the successful round trips together, in milliseconds.</param>
public sealed record SearchGroupTotals(SearchLayerTotals Requests, SearchLayerTotals OpenSearch, double TookTotalMs)
{
  /// <summary>No calls.</summary>
  public static SearchGroupTotals Zero { get; } = new(SearchLayerTotals.Zero, SearchLayerTotals.Zero, 0);
}