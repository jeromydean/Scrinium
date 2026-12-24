using System.Diagnostics.Metrics;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Search;

namespace Scrinium.Core.Tests;

public sealed class SearchActivityTests : IDisposable
{
  private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
  private static readonly TimeSpan Ms40 = TimeSpan.FromMilliseconds(40);

  private readonly FakeTimeProvider _time = new(Noon);
  private readonly TestMeterFactory _meters = new();
  private readonly SearchActivity _activity;

  public SearchActivityTests()
  {
    _activity = new SearchActivity(_time, _meters);
  }

  public void Dispose()
  {
    _activity.Dispose();
    _meters.Dispose();
  }

  [Fact]
  public void Read_RequestAndOpenSearchCall_LandInTheirBucketAndGroup()
  {
    _time.Advance(TimeSpan.FromSeconds(3));
    _activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40);
    _activity.RecordOpenSearch(SearchCallKind.Search, SearchOutcome.Succeeded, TimeSpan.FromMilliseconds(30), 20);
    _time.Advance(TimeSpan.FromSeconds(7));

    SearchActivityBucket bucket = _activity.Read().Buckets[^1];

    Assert.Equal(Noon.UtcDateTime, bucket.Start);
    Assert.Equal(new SearchGroupTotals(new SearchLayerTotals(1, 0, 40), new SearchLayerTotals(1, 0, 30), 20), bucket.Searches);
    Assert.Equal(SearchGroupTotals.Zero, bucket.FilterCounts);
  }

  [Theory]
  [InlineData(SearchCallKind.Search, 1, 0)]
  [InlineData(SearchCallKind.Similar, 1, 0)]
  [InlineData(SearchCallKind.Facets, 0, 1)]
  public void Read_Kind_CountsInItsGroup(SearchCallKind kind, long searches, long filterCounts)
  {
    _activity.RecordRequest(kind, SearchOutcome.Succeeded, Ms40);
    _activity.RecordOpenSearch(kind, SearchOutcome.Succeeded, Ms40, 5);
    _time.Advance(SearchActivity.BucketLength);

    SearchActivityBucket bucket = _activity.Read().Buckets[^1];

    Assert.Equal((searches, searches), (bucket.Searches.Requests.Count, bucket.Searches.OpenSearch.Count));
    Assert.Equal((filterCounts, filterCounts), (bucket.FilterCounts.Requests.Count, bucket.FilterCounts.OpenSearch.Count));
  }

  [Fact]
  public void Read_Failures_RaiseOnlyFailed()
  {
    _activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40);
    _activity.RecordOpenSearch(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40, 7);
    _activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Failed, TimeSpan.FromSeconds(30));
    _activity.RecordOpenSearch(SearchCallKind.Search, SearchOutcome.Failed, TimeSpan.FromSeconds(30), null);
    _time.Advance(SearchActivity.BucketLength);

    Assert.Equal(new SearchGroupTotals(new SearchLayerTotals(1, 1, 40), new SearchLayerTotals(1, 1, 40), 7), _activity.Read().Buckets[^1].Searches);
  }

  [Fact]
  public void Read_NothingHappened_Returns180CompletedZeroBucketsOldestFirst()
  {
    _time.Advance(TimeSpan.FromSeconds(4));

    SearchActivityWindow window = _activity.Read();

    Assert.Equal(180, window.Buckets.Count);
    Assert.Equal(SearchActivity.Window, window.BucketLength * window.Buckets.Count);
    Assert.Equal(Noon.UtcDateTime.AddSeconds(4), window.ReadAt);
    Assert.Equal(Enumerable.Range(0, 180).Select(i => Noon.UtcDateTime.AddMinutes(-30).AddSeconds(10 * i)), window.Buckets.Select(b => b.Start));
    Assert.All(window.Buckets, b => Assert.Equal((SearchGroupTotals.Zero, SearchGroupTotals.Zero), (b.Searches, b.FilterCounts)));
  }

  [Fact]
  public void Read_CallInTheCurrentBucket_IsNotReturnedYet()
  {
    _activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40);
    _time.Advance(TimeSpan.FromSeconds(9));

    Assert.All(_activity.Read().Buckets, b => Assert.Equal(0, b.Searches.Requests.Count));
  }

  [Fact]
  public void Read_CallExactlyAtTheEdge_GoesToTheNewBucket()
  {
    _time.Advance(TimeSpan.FromSeconds(10));
    _activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40);
    _time.Advance(TimeSpan.FromSeconds(10));

    SearchActivityBucket bucket = Assert.Single(_activity.Read().Buckets, b => b.Searches.Requests.Count == 1);
    Assert.Equal(Noon.UtcDateTime.AddSeconds(10), bucket.Start);
  }

  [Fact]
  public void Read_CallAtTheWindowsEnd_IsKeptFor30MinutesThenGone()
  {
    _activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40);

    _time.Advance(SearchActivity.Window);
    Assert.Equal(1, _activity.Read().Buckets[0].Searches.Requests.Count);

    _time.Advance(SearchActivity.BucketLength);
    Assert.All(_activity.Read().Buckets, b => Assert.Equal(0, b.Searches.Requests.Count));
  }

  [Fact]
  public void RecordRequest_SlotReusedAfterALongSilence_StartsFromZero()
  {
    _activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40);

    // 181 slots later the same slot is used again.
    _time.Advance(SearchActivity.BucketLength * (SearchActivity.BucketCount + 1));
    _activity.RecordRequest(SearchCallKind.Facets, SearchOutcome.Succeeded, Ms40);
    _time.Advance(SearchActivity.BucketLength);

    IReadOnlyList<SearchActivityBucket> buckets = _activity.Read().Buckets;
    Assert.Equal(0, buckets.Sum(b => b.Searches.Requests.Count));
    Assert.Equal(1, buckets[^1].FilterCounts.Requests.Count);
  }

  [Fact]
  public void RecordRequest_ClockWentBack_CountsInTheNewestBucket()
  {
    AdjustableTimeProvider clock = new() { Now = Noon };
    using (SearchActivity activity = new(clock, _meters))
    {
      activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40);
      clock.Now = Noon.AddMinutes(-5);
      activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, Ms40);
      clock.Now = Noon.AddSeconds(10);

      SearchActivityBucket bucket = Assert.Single(activity.Read().Buckets, b => b.Searches.Requests.Count > 0);
      Assert.Equal((Noon.UtcDateTime, 2), (bucket.Start, bucket.Searches.Requests.Count));
    }
  }

  [Theory]
  [InlineData((SearchCallKind)9, SearchOutcome.Succeeded, 1)]
  [InlineData(SearchCallKind.Search, (SearchOutcome)9, 1)]
  [InlineData(SearchCallKind.Search, SearchOutcome.Succeeded, -1)]
  public void Record_UndefinedEnumOrNegativeTime_Throws(SearchCallKind kind, SearchOutcome outcome, int elapsedMs)
  {
    TimeSpan elapsed = TimeSpan.FromMilliseconds(elapsedMs);

    Assert.Throws<ArgumentOutOfRangeException>(() => _activity.RecordRequest(kind, outcome, elapsed));
    Assert.Throws<ArgumentOutOfRangeException>(() => _activity.RecordOpenSearch(kind, outcome, elapsed, null));
  }

  [Fact]
  public void Record_Calls_ReachTheHistogramsInSecondsWithTheirTags()
  {
    List<(string Name, string? Unit, double Value, string? Kind, string? Outcome)> seen = [];
    using (MeterListener listener = new())
    {
      listener.InstrumentPublished = (instrument, l) =>
      {
        if (ReferenceEquals(instrument.Meter.Scope, _meters))
        {
          Assert.Equal("Scrinium.Search", instrument.Meter.Name);
          l.EnableMeasurementEvents(instrument);
        }
      };
      listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
      {
        Dictionary<string, object?> named = new(tags.ToArray());
        seen.Add((instrument.Name, instrument.Unit, value, named["scrinium.search.kind"] as string, named["scrinium.search.outcome"] as string));
      });
      listener.Start();

      _activity.RecordRequest(SearchCallKind.Similar, SearchOutcome.Succeeded, Ms40);
      _activity.RecordOpenSearch(SearchCallKind.Facets, SearchOutcome.Succeeded, TimeSpan.FromMilliseconds(30), 20);
      _activity.RecordOpenSearch(SearchCallKind.Search, SearchOutcome.Failed, TimeSpan.FromSeconds(2), null);
    }

    Assert.Equal(
      [
        ("scrinium.search.request.duration", "s", 0.04, "similar", "succeeded"),
        ("scrinium.search.opensearch.duration", "s", 0.03, "facets", "succeeded"),
        ("scrinium.search.opensearch.took", "s", 0.02, "facets", "succeeded"),
        ("scrinium.search.opensearch.duration", "s", 2.0, "search", "failed"),
      ],
      seen);
  }

  [Fact]
  public void RecordRequest_ManyThreads_LosesNothing()
  {
    Parallel.For(0, 10_000, _ => _activity.RecordRequest(SearchCallKind.Search, SearchOutcome.Succeeded, TimeSpan.FromMilliseconds(1)));
    _time.Advance(SearchActivity.BucketLength);

    Assert.Equal(new SearchLayerTotals(10_000, 0, 10_000), _activity.Read().Buckets[^1].Searches.Requests);
  }

  [Fact]
  public void Constructor_NullArgument_Throws()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => new SearchActivity(null!, _meters));
    Assert.Throws<ArgumentNullException>(() => new SearchActivity(_time, null!));
  }

  // FakeTimeProvider refuses to go back.
  private sealed class AdjustableTimeProvider : TimeProvider
  {
    public DateTimeOffset Now { get; set; }

    public override DateTimeOffset GetUtcNow() => Now;
  }
}