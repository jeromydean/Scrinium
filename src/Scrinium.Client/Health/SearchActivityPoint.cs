namespace Scrinium.Client.Health;

/// <summary>One bucket of the System status page's search charts (ADMIN-4). An average is <c>null</c> when there was nothing to average.</summary>
/// <param name="LocalAt">When the bucket starts, in the clock's local time zone.</param>
/// <param name="SearchesPerMinute">Successful searches, as a rate per minute.</param>
/// <param name="FilterCountsPerMinute">Successful filter counts, as a rate per minute.</param>
/// <param name="FailedPerMinute">Failed API requests of both groups, as a rate per minute.</param>
/// <param name="RequestMs">A search's average time in the API.</param>
/// <param name="OpenSearchMs">A search's average OpenSearch round trip.</param>
/// <param name="TookMs">A search's average time inside OpenSearch.</param>
/// <param name="FilterCountsMs">A filter count's average time in the API.</param>
public sealed record SearchActivityPoint(
  DateTime LocalAt,
  double SearchesPerMinute,
  double FilterCountsPerMinute,
  double FailedPerMinute,
  double? RequestMs,
  double? OpenSearchMs,
  double? TookMs,
  double? FilterCountsMs);