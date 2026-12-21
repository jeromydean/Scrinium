namespace Scrinium.SearchBenchmark.Running;

/// <summary>p50, p95 and p99 of a set of timings, in milliseconds; <c>null</c> percentiles when there were none.</summary>
/// <param name="Count">How many timings.</param>
/// <param name="P50">The median.</param>
/// <param name="P95">The 95th percentile.</param>
/// <param name="P99">The 99th percentile.</param>
public sealed record LatencySummary(int Count, double? P50, double? P95, double? P99)
{
  /// <summary>Summarizes <paramref name="values"/>.</summary>
  public static LatencySummary From(IReadOnlyCollection<double> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    return new LatencySummary(
      values.Count,
      Percentiles.NearestRank(values, 50),
      Percentiles.NearestRank(values, 95),
      Percentiles.NearestRank(values, 99));
  }
}