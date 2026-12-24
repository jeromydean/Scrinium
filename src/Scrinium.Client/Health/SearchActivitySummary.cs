using System.Globalization;
using Scrinium.Client.Api.Health;

namespace Scrinium.Client.Health;

/// <summary>
/// What the System status page shows of an API process's search activity (ADMIN-4): the charts' points and the texts,
/// worked out from the totals the API sent. Failures are in no average.
/// </summary>
/// <param name="Points">One point per bucket since the process started, oldest first.</param>
/// <param name="LastMinuteText">"Last minute: 24 searches · 41 ms average".</param>
/// <param name="WindowText">
/// "Last 30 minutes: 612 searches · 47 ms average · 2 failed" ("Since 14:02: …" after a restart), or "No searches in
/// the last 30 minutes.". The failed count is of both groups, as the chart's Failed line.
/// </param>
/// <param name="BreakdownText">Where a search's average time went, or <c>null</c> without searches.</param>
/// <param name="InstanceText">"Counted by the API on host-1 since 14:02.".</param>
/// <param name="ReplicaWarning">That other API instances aren't counted, or <c>null</c> with one.</param>
public sealed record SearchActivitySummary(
  IReadOnlyList<SearchActivityPoint> Points,
  string LastMinuteText,
  string WindowText,
  string? BreakdownText,
  string InstanceText,
  string? ReplicaWarning)
{
  private const int SecondsPerMinute = 60;

  /// <summary>Summarizes <paramref name="report"/>.</summary>
  /// <param name="report">What the API sent.</param>
  /// <param name="liveApiInstances">How many API instances are running.</param>
  /// <param name="now">The current time.</param>
  /// <param name="zone">The time zone of the times shown.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">The report's bucket length isn't positive.</exception>
  public static SearchActivitySummary Of(SearchActivityReport report, int liveApiInstances, DateTimeOffset now, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(report);
    ArgumentNullException.ThrowIfNull(zone);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(report.BucketSeconds, nameof(report));

    // The bucket the process started in is the first one it knows.
    DateTime startedAt = DateTime.SpecifyKind(report.StartedAt, DateTimeKind.Utc);
    List<SearchActivityBucket> kept = report.Buckets.Where(b => Utc(b.Start).AddSeconds(report.BucketSeconds) > startedAt).ToList();
    bool isWholeWindow = kept.Count == report.Buckets.Count;
    string since = HealthText.Since(startedAt, now, zone) ?? string.Empty;
    IEnumerable<SearchActivityBucket> lastMinute = kept.TakeLast(Math.Max(1, SecondsPerMinute / report.BucketSeconds));

    return new SearchActivitySummary(
      kept.Select(b => PointOf(b, report.BucketSeconds, zone)).ToList(),
      "Last minute: " + SearchesText(lastMinute),
      WindowTextOf(kept, isWholeWindow, since),
      BreakdownOf(kept),
      $"Counted by the API on {report.Host} {since}.",
      liveApiInstances > 1
        ? string.Format(CultureInfo.InvariantCulture, "{0} API instances are running; this shows only the one that answered ({1}).", liveApiInstances, report.Host)
        : null);
  }

  private static SearchActivityPoint PointOf(SearchActivityBucket bucket, int bucketSeconds, TimeZoneInfo zone)
  {
    double PerMinute(long count) => (double)count * SecondsPerMinute / bucketSeconds;
    SearchGroupTotals searches = bucket.Searches;
    SearchGroupTotals filterCounts = bucket.FilterCounts;
    return new SearchActivityPoint(
      TimeZoneInfo.ConvertTimeFromUtc(Utc(bucket.Start), zone),
      PerMinute(searches.Count),
      PerMinute(filterCounts.Count),
      PerMinute(searches.Failed + filterCounts.Failed),
      Average(searches.TotalMs, searches.Count),
      Average(searches.OpenSearchTotalMs, searches.OpenSearchCount),
      Average(searches.TookTotalMs, searches.OpenSearchCount),
      Average(filterCounts.TotalMs, filterCounts.Count));
  }

  private static string WindowTextOf(IReadOnlyList<SearchActivityBucket> buckets, bool isWholeWindow, string since)
  {
    long failed = buckets.Sum(b => b.Searches.Failed + b.FilterCounts.Failed);
    if (failed == 0 && buckets.Sum(b => b.Searches.Count) == 0)
    {
      return isWholeWindow ? "No searches in the last 30 minutes." : $"No searches {since}.";
    }

    string span = isWholeWindow ? "Last 30 minutes" : "S" + since[1..];
    string text = span + ": " + SearchesText(buckets);
    return failed == 0 ? text : text + string.Format(CultureInfo.InvariantCulture, " · {0:N0} failed", failed);
  }

  private static string SearchesText(IEnumerable<SearchActivityBucket> buckets)
  {
    List<SearchGroupTotals> searches = buckets.Select(b => b.Searches).ToList();
    long count = searches.Sum(s => s.Count);
    string text = count == 1 ? "1 search" : string.Format(CultureInfo.InvariantCulture, "{0:N0} searches", count);
    return Average(searches.Sum(s => s.TotalMs), count) is { } average ? $"{text} · {Ms(average)} average" : text;
  }

  private static string? BreakdownOf(IReadOnlyList<SearchActivityBucket> buckets)
  {
    long calls = buckets.Sum(b => b.Searches.OpenSearchCount);
    return Average(buckets.Sum(b => b.Searches.TotalMs), buckets.Sum(b => b.Searches.Count)) is { } request
      && Average(buckets.Sum(b => b.Searches.OpenSearchTotalMs), calls) is { } roundTrip
      && Average(buckets.Sum(b => b.Searches.TookTotalMs), calls) is { } took
      ? $"Of {Ms(request)} in the API: OpenSearch round trip {Ms(roundTrip)}, inside OpenSearch {Ms(took)}"
      : null;
  }

  private static double? Average(double total, long count) => count == 0 ? null : total / count;

  private static string Ms(double milliseconds) => string.Format(CultureInfo.InvariantCulture, "{0:0} ms", milliseconds);

  private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}