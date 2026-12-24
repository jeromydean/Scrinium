using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Scrinium.Core.Search;

/// <summary>
/// Counts and times this process's search calls (ADMIN-4), for System status and, through the <see cref="MeterName"/>
/// meter, for a metrics exporter. Register it as a singleton.
/// </summary>
/// <remarks>
/// <para>Three layers are timed, so a slow database, network or cluster can be told apart:</para>
/// <list type="bullet">
/// <item><description><b>API request</b> (<see cref="RecordRequest"/>): the whole endpoint, OpenSearch plus PostgreSQL and the caches.</description></item>
/// <item><description><b>OpenSearch round trip</b> (<see cref="RecordOpenSearch"/>): from before the request is sent to the end of reading the answer,
/// retries included, without building or parsing JSON.</description></item>
/// <item><description><b>Took</b>: OpenSearch's own time, from its answer.</description></item>
/// </list>
/// <para>
/// The window is kept in this process's memory only: it is lost on restart, and with several API instances each one
/// has its own. Summing instances is the meter's job. Buckets are aligned to whole multiples of
/// <see cref="BucketLength"/> since the Unix epoch, and a call counts in the bucket it ended in.
/// </para>
/// </remarks>
public sealed class SearchActivity : IDisposable
{
  /// <summary>How long each bucket is.</summary>
  public static readonly TimeSpan BucketLength = TimeSpan.FromSeconds(10);

  /// <summary>How far back <see cref="Read"/> reaches.</summary>
  public static readonly TimeSpan Window = TimeSpan.FromMinutes(30);

  /// <summary>How many completed buckets <see cref="Read"/> returns.</summary>
  public const int BucketCount = 180;

  /// <summary>The meter's name.</summary>
  public const string MeterName = "Scrinium.Search";

  /// <summary>The instrument for the whole API requests, in seconds.</summary>
  public const string RequestDurationName = "scrinium.search.request.duration";

  /// <summary>The instrument for the OpenSearch round trips, in seconds.</summary>
  public const string OpenSearchDurationName = "scrinium.search.opensearch.duration";

  /// <summary>The instrument for OpenSearch's own time, in seconds; successes only.</summary>
  public const string OpenSearchTookName = "scrinium.search.opensearch.took";

  /// <summary>The tag naming the kind of call: <c>search</c>, <c>similar</c> or <c>facets</c>.</summary>
  public const string KindTag = "scrinium.search.kind";

  /// <summary>The tag naming the outcome: <c>succeeded</c> or <c>failed</c>.</summary>
  public const string OutcomeTag = "scrinium.search.outcome";

  // The completed buckets and the current one.
  private const int SlotCount = BucketCount + 1;

  private readonly TimeProvider _timeProvider;
  private readonly Meter _meter;
  private readonly Histogram<double> _requestDuration;
  private readonly Histogram<double> _openSearchDuration;
  private readonly Histogram<double> _openSearchTook;
  private readonly Lock _lock = new();
  private readonly Slot[] _slots;
  private long _newest = long.MinValue;

  /// <summary>Creates an empty window and the meter.</summary>
  /// <param name="timeProvider">The clock that decides which bucket a call falls in.</param>
  /// <param name="meterFactory">Makes the meter.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchActivity(TimeProvider timeProvider, IMeterFactory meterFactory)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(meterFactory);
    _timeProvider = timeProvider;
    _slots = [.. Enumerable.Range(0, SlotCount).Select(_ => new Slot())];
    _meter = meterFactory.Create(MeterName);
    _requestDuration = _meter.CreateHistogram<double>(RequestDurationName, "s", "How long search requests took in the API.");
    _openSearchDuration = _meter.CreateHistogram<double>(OpenSearchDurationName, "s", "How long OpenSearch round trips took, retries included.");
    _openSearchTook = _meter.CreateHistogram<double>(OpenSearchTookName, "s", "OpenSearch's own time for a search.");
  }

  /// <summary>Records a whole API request that just ended.</summary>
  /// <param name="kind">What it was for.</param>
  /// <param name="outcome">How it ended.</param>
  /// <param name="elapsed">How long it took.</param>
  /// <exception cref="ArgumentOutOfRangeException">An enum value is undefined, or <paramref name="elapsed"/> is negative.</exception>
  public void RecordRequest(SearchCallKind kind, SearchOutcome outcome, TimeSpan elapsed)
  {
    Check(kind, outcome, elapsed);
    lock (_lock)
    {
      CurrentGroup(kind).Requests.Add(outcome, elapsed);
    }

    _requestDuration.Record(elapsed.TotalSeconds, Tags(kind, outcome));
  }

  /// <summary>Records an OpenSearch round trip that just ended.</summary>
  /// <param name="kind">What it was for.</param>
  /// <param name="outcome">How it ended.</param>
  /// <param name="elapsed">How long it took.</param>
  /// <param name="tookMs">OpenSearch's own time in milliseconds; <c>null</c> on a failure, where it is ignored.</param>
  /// <exception cref="ArgumentOutOfRangeException">An enum value is undefined, or <paramref name="elapsed"/> is negative.</exception>
  public void RecordOpenSearch(SearchCallKind kind, SearchOutcome outcome, TimeSpan elapsed, long? tookMs)
  {
    Check(kind, outcome, elapsed);
    long? took = outcome == SearchOutcome.Succeeded ? tookMs : null;
    lock (_lock)
    {
      GroupSum group = CurrentGroup(kind);
      group.OpenSearch.Add(outcome, elapsed);
      group.TookTotalMs += took ?? 0;
    }

    TagList tags = Tags(kind, outcome);
    _openSearchDuration.Record(elapsed.TotalSeconds, tags);
    if (took is { } ms)
    {
      _openSearchTook.Record(ms / 1000.0, tags);
    }
  }

  /// <summary>
  /// Returns the <see cref="BucketCount"/> completed buckets that end where the current one starts, oldest first, with
  /// zeros where nothing happened.
  /// </summary>
  public SearchActivityWindow Read()
  {
    List<SearchActivityBucket> buckets = new(BucketCount);
    lock (_lock)
    {
      DateTimeOffset now = _timeProvider.GetUtcNow();
      long current = Math.Max(BucketOf(now), _newest);
      for (long number = current - BucketCount; number < current; number++)
      {
        Slot slot = SlotOf(number);
        DateTime start = DateTime.UnixEpoch.AddTicks(BucketLength.Ticks * number);
        buckets.Add(slot.Number == number
          ? new SearchActivityBucket(start, slot.Searches.ToTotals(), slot.FilterCounts.ToTotals())
          : new SearchActivityBucket(start, SearchGroupTotals.Zero, SearchGroupTotals.Zero));
      }

      return new SearchActivityWindow(now.UtcDateTime, BucketLength, buckets);
    }
  }

  /// <summary>Disposes the meter.</summary>
  public void Dispose() => _meter.Dispose();

  private static void Check(SearchCallKind kind, SearchOutcome outcome, TimeSpan elapsed)
  {
    if (!Enum.IsDefined(kind))
    {
      throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of search call.");
    }

    if (!Enum.IsDefined(outcome))
    {
      throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Unknown outcome.");
    }

    ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
  }

  private static TagList Tags(SearchCallKind kind, SearchOutcome outcome) => new()
  {
    {
      KindTag, kind switch
      {
        SearchCallKind.Search => "search",
        SearchCallKind.Similar => "similar",
        _ => "facets",
      }
    },
    { OutcomeTag, outcome == SearchOutcome.Succeeded ? "succeeded" : "failed" },
  };

  private static long BucketOf(DateTimeOffset at) => (at.UtcTicks - DateTime.UnixEpoch.Ticks) / BucketLength.Ticks;

  private Slot SlotOf(long number) => _slots[(int)(((number % SlotCount) + SlotCount) % SlotCount)];

  // Call it inside the lock. When the clock went back, the newest bucket seen takes the call.
  private GroupSum CurrentGroup(SearchCallKind kind)
  {
    _newest = Math.Max(BucketOf(_timeProvider.GetUtcNow()), _newest);
    Slot slot = SlotOf(_newest);
    if (slot.Number != _newest)
    {
      slot.Number = _newest;
      slot.Searches = new GroupSum();
      slot.FilterCounts = new GroupSum();
    }

    return kind == SearchCallKind.Facets ? slot.FilterCounts : slot.Searches;
  }

  private sealed class Slot
  {
    public long Number { get; set; } = long.MinValue;

    public GroupSum Searches { get; set; } = new();

    public GroupSum FilterCounts { get; set; } = new();
  }

  private sealed class GroupSum
  {
    public LayerSum Requests { get; } = new();

    public LayerSum OpenSearch { get; } = new();

    public double TookTotalMs { get; set; }

    public SearchGroupTotals ToTotals() => new(Requests.ToTotals(), OpenSearch.ToTotals(), TookTotalMs);
  }

  private sealed class LayerSum
  {
    private long _count;
    private long _failed;
    private double _totalMs;

    public void Add(SearchOutcome outcome, TimeSpan elapsed)
    {
      if (outcome == SearchOutcome.Failed)
      {
        _failed++;
        return;
      }

      _count++;
      _totalMs += elapsed.TotalMilliseconds;
    }

    public SearchLayerTotals ToTotals() => new(_count, _failed, _totalMs);
  }
}