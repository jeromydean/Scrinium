using Scrinium.Core.Search;

namespace Scrinium.API.Endpoints;

/// <summary>One group's totals in a <see cref="SearchActivityBucketResponse"/> (ADMIN-4). Failures are in no count and no time.</summary>
/// <param name="Count">The API requests that succeeded.</param>
/// <param name="Failed">The API requests that failed.</param>
/// <param name="TotalMs">How long the successful requests took together.</param>
/// <param name="OpenSearchCount">The OpenSearch round trips that succeeded.</param>
/// <param name="OpenSearchFailed">The OpenSearch round trips that failed.</param>
/// <param name="OpenSearchTotalMs">How long the successful round trips took together.</param>
/// <param name="TookTotalMs">OpenSearch's own time for them together.</param>
public sealed record SearchGroupTotalsResponse(
  long Count,
  long Failed,
  double TotalMs,
  long OpenSearchCount,
  long OpenSearchFailed,
  double OpenSearchTotalMs,
  double TookTotalMs)
{
  /// <summary>Maps <paramref name="totals"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="totals"/> is null.</exception>
  public static SearchGroupTotalsResponse From(SearchGroupTotals totals)
  {
    ArgumentNullException.ThrowIfNull(totals);
    return new SearchGroupTotalsResponse(
      totals.Requests.Count,
      totals.Requests.Failed,
      totals.Requests.TotalMs,
      totals.OpenSearch.Count,
      totals.OpenSearch.Failed,
      totals.OpenSearch.TotalMs,
      totals.TookTotalMs);
  }
}