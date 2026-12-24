using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;

namespace Scrinium.Client.Tests.Health;

// ADMIN-4: what System status shows of the totals the API sends.
public sealed class SearchActivitySummaryTests
{
  private static readonly SearchGroupTotals None = HealthTestData.NoSearches;

  [Fact]
  public void Of_Bucket_GivesRatesPerMinuteAndAverages()
  {
    SearchActivitySummary summary = Summarize(null, (1, new SearchGroupTotals(4, 1, 200, 2, 0, 60, 30), new SearchGroupTotals(3, 2, 90, 3, 0, 45, 30)));

    Assert.Equal(180, summary.Points.Count);
    Assert.Equal(new SearchActivityPoint(HealthTestData.CheckedAt.AddSeconds(-10), 24, 18, 18, 50, 30, 15, 30), summary.Points[^1]);
  }

  [Fact]
  public void Of_EmptyBucket_HasZeroRatesAndNoAverages()
  {
    SearchActivitySummary summary = Summarize(null);

    Assert.Equal(new SearchActivityPoint(HealthTestData.CheckedAt.AddMinutes(-30), 0, 0, 0, null, null, null, null), summary.Points[0]);
  }

  [Fact]
  public void Of_AnotherZone_PointsUseItsTime()
  {
    TimeZoneInfo plus5 = TimeZoneInfo.CreateCustomTimeZone("Plus5", TimeSpan.FromHours(5), "Plus5", "Plus5");

    SearchActivitySummary summary = SearchActivitySummary.Of(HealthTestData.Searches(), 1, HealthTestData.CheckedAt, plus5);

    Assert.Equal(HealthTestData.CheckedAt.AddHours(5).AddSeconds(-10), summary.Points[^1].LocalAt);
    Assert.Equal("Counted by the API on host-a since 17:00.", summary.InstanceText);
  }

  [Fact]
  public void Of_RecentRestart_DropsOlderBucketsAndSaysSince()
  {
    // Started in the middle of the third bucket from the end, which it therefore still counts.
    SearchActivitySummary summary = Summarize(HealthTestData.CheckedAt.AddSeconds(-25), (3, Searches(2, 100), None), (4, Searches(50, 100), None));

    Assert.Equal(3, summary.Points.Count);
    Assert.Equal("Since 13:59: 2 searches · 50 ms average", summary.WindowText);
    Assert.Equal("Counted by the API on host-a since 13:59.", summary.InstanceText);
  }

  [Fact]
  public void Of_NoSearches_SaysSo()
  {
    Assert.Equal("No searches in the last 30 minutes.", Summarize(null).WindowText);
    Assert.Equal("No searches since 13:50.", Summarize(HealthTestData.CheckedAt.AddMinutes(-10)).WindowText);
    Assert.Equal("Last minute: 0 searches", Summarize(null).LastMinuteText);
    Assert.Null(Summarize(null).BreakdownText);
  }

  [Fact]
  public void Of_OneSearch_IsSingular()
  {
    SearchActivitySummary summary = Summarize(null, (6, Searches(1, 41.4), None));

    Assert.Equal("Last minute: 1 search · 41 ms average", summary.LastMinuteText);
    Assert.Equal("Last 30 minutes: 1 search · 41 ms average", summary.WindowText);
  }

  [Fact]
  public void Of_SearchesInAndBeforeTheLastMinute_EachSpanAveragesItsOwn()
  {
    SearchActivitySummary summary = Summarize(null, (1, Searches(24, 24 * 41), None), (7, Searches(1200, 1200 * 50), None));

    Assert.Equal("Last minute: 24 searches · 41 ms average", summary.LastMinuteText);
    Assert.Equal("Last 30 minutes: 1,224 searches · 50 ms average", summary.WindowText);
  }

  [Fact]
  public void Of_FailuresOfEitherGroup_AreCountedInTheWindowText()
  {
    SearchActivitySummary summary = Summarize(null, (1, Searches(3, 90) with { Failed = 1 }, None with { Failed = 1 }));

    Assert.Equal("Last 30 minutes: 3 searches · 30 ms average · 2 failed", summary.WindowText);
  }

  [Fact]
  public void Of_OnlyFailures_DoesNotSayNothingHappened()
  {
    Assert.Equal("Last 30 minutes: 0 searches · 2 failed", Summarize(null, (1, None with { Failed = 2 }, None)).WindowText);
  }

  [Fact]
  public void Of_Searches_BreaksTheAverageDown()
  {
    Assert.Equal(
      "Of 47 ms in the API: OpenSearch round trip 31 ms, inside OpenSearch 25 ms",
      Summarize(null, (1, new SearchGroupTotals(2, 0, 94, 2, 0, 62, 50), None)).BreakdownText);
  }

  [Theory]
  [InlineData(0, null)]
  [InlineData(1, null)]
  [InlineData(2, "2 API instances are running; this shows only the one that answered (host-a).")]
  public void Of_LiveApiInstances_WarnsFromTwo(int live, string? expected)
  {
    Assert.Equal(expected, SearchActivitySummary.Of(HealthTestData.Searches(), live, HealthTestData.CheckedAt, TimeZoneInfo.Utc).ReplicaWarning);
  }

  [Fact]
  public void Of_BadArguments_Throws()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => SearchActivitySummary.Of(null!, 1, HealthTestData.CheckedAt, TimeZoneInfo.Utc));
    Assert.Throws<ArgumentNullException>(() => SearchActivitySummary.Of(HealthTestData.Searches(), 1, HealthTestData.CheckedAt, null!));
    Assert.Throws<ArgumentOutOfRangeException>(() => SearchActivitySummary.Of(HealthTestData.Searches() with { BucketSeconds = 0 }, 1, HealthTestData.CheckedAt, TimeZoneInfo.Utc));
  }

  private static SearchGroupTotals Searches(long count, double totalMs) => new(count, 0, totalMs, count, 0, totalMs, totalMs);

  private static SearchActivitySummary Summarize(DateTime? startedAt, params (int FromEnd, SearchGroupTotals Searches, SearchGroupTotals FilterCounts)[] busy) =>
    SearchActivitySummary.Of(HealthTestData.Searches(startedAt, busy), 1, HealthTestData.CheckedAt, TimeZoneInfo.Utc);
}