namespace Scrinium.Client.Api.Health;

/// <summary>One group's totals in a <see cref="SearchActivityBucket"/> (ADMIN-4). Failures are in no count and no time.</summary>
/// <param name="Count">The API requests that succeeded.</param>
/// <param name="Failed">The API requests that failed.</param>
/// <param name="TotalMs">How long the successful requests took together.</param>
/// <param name="OpenSearchCount">The OpenSearch round trips that succeeded.</param>
/// <param name="OpenSearchFailed">The OpenSearch round trips that failed.</param>
/// <param name="OpenSearchTotalMs">How long the successful round trips took together.</param>
/// <param name="TookTotalMs">OpenSearch's own time for them together.</param>
public sealed record SearchGroupTotals(
  long Count,
  long Failed,
  double TotalMs,
  long OpenSearchCount,
  long OpenSearchFailed,
  double OpenSearchTotalMs,
  double TookTotalMs);