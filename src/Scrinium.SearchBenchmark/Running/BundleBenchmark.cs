using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Engines;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>
/// The bundles suite's run phase (SEARCH-24): sends every query to today's index and to the one with bundle entries, in
/// turn, each time as a user neither has seen. Every answer from bundle entries is checked exactly against the generated
/// text: the total, the order (bundles with all words on one page first) and each row's matching pages.
/// </summary>
public sealed class BundleBenchmark
{
  /// <summary>The share today's counts may be off: they are <c>cardinality</c> estimates, the facets' with a low threshold.</summary>
  public const double TodayTolerance = 0.03;

  private const int RewriteRepeats = 20;

  private static readonly int[] RewriteSizes = [1, 10, 100, 1000];

  private readonly OpenSearchBenchEngine _today;
  private readonly OpenSearchBenchEngine _bundles;
  private readonly BenchWorld _world;
  private readonly BenchDocuments _documents;
  private readonly BenchProperties _properties;
  private readonly RunSettings _settings;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;
  private readonly QueryWords _words;
  private readonly Dictionary<string, ExpectedMatches> _expected = new(StringComparer.Ordinal);
  private readonly Dictionary<string, int> _bundleIndexes;
  private int _exactChecks;
  private int _todayChecks;
  private long _requestUsers;
  private List<BenchBundle>? _filtered;

  /// <summary>Creates the runner.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public BundleBenchmark(OpenSearchBenchEngine today, OpenSearchBenchEngine bundles, BenchWorld world, BenchDocuments documents, RunSettings settings, TimeProvider time, TextWriter output)
  {
    ArgumentNullException.ThrowIfNull(today);
    ArgumentNullException.ThrowIfNull(bundles);
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(documents);
    ArgumentNullException.ThrowIfNull(settings);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(output);
    _today = today;
    _bundles = bundles;
    _world = world;
    _documents = documents;
    _settings = settings;
    _time = time;
    _output = output;
    _properties = new BenchProperties(world.Shape);
    _words = QueryWords.For(world);
    _bundleIndexes = world.Bundles.ToDictionary(b => b.Id.ToString("D"), b => b.Index, StringComparer.Ordinal);
  }

  /// <summary>Runs every measurement.</summary>
  /// <param name="todayLoad">How today's index was loaded.</param>
  /// <param name="bundleLoad">How the index with bundle entries was loaded.</param>
  /// <param name="ct">Stops the run.</param>
  /// <exception cref="BenchmarkMismatchException">An answer differs from the generated data.</exception>
  public async Task<BundleResults> RunAsync(BenchMeta todayLoad, BenchMeta bundleLoad, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(todayLoad);
    ArgumentNullException.ThrowIfNull(bundleLoad);
    long started = _time.GetTimestamp();

    await _output.WriteLineAsync("Reading the generated text for the expected matches");
    ReadExpected();

    IndexStatus todayIndex = await StatusAsync(_today, ct);
    IndexStatus bundleIndex = await StatusAsync(_bundles, ct);
    IReadOnlyDictionary<UserProfile, IReadOnlyList<BenchUser>> pools = UserProfiles.Select(_world);
    List<UserProfile> profiles = UserProfiles.All.Where(p => pools[p].Count > 0).ToList();
    await _today.ClearCachesAsync(ct);
    await _bundles.ClearCachesAsync(ct);

    List<BundlePoint> points = [];
    foreach (BundleQueryKind kind in BundleQueryKinds.All)
    {
      for (int i = 0; i < _settings.Warmup; i++)
      {
        await MeasureBothAsync(kind, pools[profiles[i % profiles.Count]], i, ct);
      }

      foreach (UserProfile profile in profiles)
      {
        List<(Sample Today, Sample Bundles)> samples = [];
        for (int i = 0; i < _settings.Requests; i++)
        {
          samples.Add(await MeasureBothAsync(kind, pools[profile], i, ct));
        }

        BundlePoint point = Point(kind, profile, samples);
        points.Add(point);
        await _output.WriteLineAsync(string.Format(
          CultureInfo.InvariantCulture,
          "  {0} | {1}: today p95 {2:N0} ms, {3:N0} hits; bundle entries p95 {4:N0} ms, {5:N0} hits",
          kind.Label(),
          profile.Label(),
          point.TodayTook.P95 ?? 0,
          point.TodayHits,
          point.BothTook.P95 ?? 0,
          point.BundleHits));
      }
    }

    List<EntryRewrite> rewrites = await MeasureRewritesAsync(ct);
    await _output.WriteLineAsync("Merging both indexes into one segment");
    await _today.MergeToOneSegmentAsync(ct);
    await _bundles.MergeToOneSegmentAsync(ct);
    EngineSystemInfo system = await _bundles.SystemInfoAsync(ct);
    return new BundleResults
    {
      Machine = new MachineInfo(RuntimeInformation.OSDescription, Environment.ProcessorCount, system.Version, system.Processors, system.PhysicalMemoryBytes, system.HeapMaxBytes),
      Shape = _world.Shape,
      Settings = _settings,
      Bundles = _world.Bundles.Count,
      LongBundles = _world.Bundles.Count(b => b.SheetCount >= DataShape.LongBundleMinimum),
      LargestBundle = _world.Bundles.Max(b => b.SheetCount),
      TodayIndex = todayIndex,
      BundleIndex = bundleIndex,
      TodayMerged = await StatusAsync(_today, ct),
      BundleMerged = await StatusAsync(_bundles, ct),
      TodayLoadSeconds = todayLoad.Seconds,
      BundleLoadSeconds = bundleLoad.Seconds,
      Points = points,
      Rewrites = rewrites,
      ExactChecks = _exactChecks,
      TodayChecks = _todayChecks,
      FinishedAt = _time.GetUtcNow(),
      Duration = _time.GetElapsedTime(started),
    };
  }

  /// <summary>
  /// Checks the order of a two-word search's rows: every bundle with both words on one page before every other one, and
  /// none of them missing while there is room.
  /// </summary>
  /// <param name="rows">Per row, whether the bundle has both words on one page.</param>
  /// <param name="visibleTogether">How many such bundles the user may see.</param>
  /// <param name="pageRows">How many rows were asked for.</param>
  /// <exception cref="BenchmarkMismatchException">The order is wrong.</exception>
  public static void VerifyOrder(IReadOnlyList<bool> rows, int visibleTogether, int pageRows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    int leading = rows.TakeWhile(together => together).Count();
    int expected = Math.Min(visibleTogether, pageRows);
    if (leading != expected || rows.Skip(leading).Any(together => together))
    {
      throw new BenchmarkMismatchException(string.Format(
        CultureInfo.InvariantCulture,
        "{0} rows with both words on one page lead the results, expected {1}.",
        leading,
        expected));
    }
  }

  private async Task<(Sample Today, Sample Bundles)> MeasureBothAsync(BundleQueryKind kind, IReadOnlyList<BenchUser> pool, int request, CancellationToken ct)
  {
    BundleQuery query = BundleQuery.For(kind, request, _words);
    BenchUser user = NextUser(pool, request);

    // The other index goes first every other time.
    if (request % 2 == 0)
    {
      Sample today = await MeasureTodayAsync(kind, query, user, ct);
      return (today, await MeasureBundlesAsync(kind, query, user, ct));
    }

    Sample bundles = await MeasureBundlesAsync(kind, query, user, ct);
    return (await MeasureTodayAsync(kind, query, user, ct), bundles);
  }

  private async Task<Sample> MeasureTodayAsync(BundleQueryKind kind, BundleQuery query, BenchUser user, CancellationToken ct)
  {
    SelectResult result;
    if (kind.IsFacets())
    {
      (string json, double roundTrip) = await _today.SendSearchAsync(BundleRequests.BuildFacetsToday(kind, query, user.Tokens, _properties), ct);
      result = OpenSearchBenchEngine.ParseFacets(json, roundTrip);
    }
    else
    {
      (string json, double roundTrip) = await _today.SendSearchAsync(BundleRequests.BuildToday(query, user.Tokens, BenchmarkRunner.PageRows), ct);
      result = OpenSearchBenchEngine.ParseSearch(json, roundTrip, false);
    }

    long expected = Expected(kind, query, user, wholeBundles: false);
    if (Math.Abs(result.NumFound - expected) > expected * TodayTolerance)
    {
      throw Mismatch(kind, query, user, "today's index", result.NumFound, expected);
    }

    _todayChecks++;
    return new Sample(result.QTimeMs, 0, result.RoundTripMs, result.NumFound);
  }

  private async Task<Sample> MeasureBundlesAsync(BundleQueryKind kind, BundleQuery query, BenchUser user, CancellationToken ct)
  {
    long expected = Expected(kind, query, user, wholeBundles: true);
    if (kind.IsFacets())
    {
      (string json, double facetsRoundTrip) = await _bundles.SendSearchAsync(BundleRequests.BuildFacets(kind, query, user.Tokens, _properties), ct);
      SheetFacetResult facets = OpenSearchFacetsQuery.Parse(json, HistogramInterval.Day);
      long types = facets.DocumentTypes.Sum(c => c.Count);
      if (types != expected)
      {
        throw Mismatch(kind, query, user, "the document type counts", types, expected);
      }

      // Every bundle has one file here, so without filters the file types add up to the total too.
      if (kind != BundleQueryKind.FacetsFiltered && facets.FileTypes.Sum(c => c.Count) != expected)
      {
        throw Mismatch(kind, query, user, "the file type counts", facets.FileTypes.Sum(c => c.Count), expected);
      }

      _exactChecks++;
      return new Sample(facets.TookMs, 0, facetsRoundTrip, types);
    }

    (string firstJson, double firstRoundTrip) = await _bundles.SendSearchAsync(BundleRequests.BuildFirst(query, user.Tokens, BenchmarkRunner.PageRows), ct);
    SelectResult first = BundleRequests.ParseFirst(firstJson, firstRoundTrip);
    if (first.NumFound != expected || first.BundleIds.Count != Math.Min(expected, BenchmarkRunner.PageRows))
    {
      throw Mismatch(kind, query, user, "bundle entries", first.NumFound, expected);
    }

    // A blank search needs no second request: the entry names the bundle's first page.
    double secondTook = 0;
    double secondRoundTrip = 0;
    if (!query.IsBlank && first.BundleIds.Count > 0)
    {
      (string secondJson, secondRoundTrip) = await _bundles.SendSearchAsync(BundleRequests.BuildSecond(query, first.BundleIds, user.Tokens), ct);
      (int took, IReadOnlyList<PageHit> pages) = BundleRequests.ParseSecond(secondJson);
      secondTook = took;
      VerifyRows(kind, query, user, first.BundleIds, pages);
    }

    _exactChecks++;
    return new Sample(first.QTimeMs, secondTook, firstRoundTrip + secondRoundTrip, first.NumFound);
  }

  private void VerifyRows(BundleQueryKind kind, BundleQuery query, BenchUser user, IReadOnlyList<string> bundleIds, IReadOnlyList<PageHit> pages)
  {
    ExpectedMatches expected = _expected[query.Text];
    Dictionary<string, PageHit> byBundle = pages.ToDictionary(p => p.BundleId, StringComparer.Ordinal);
    foreach (string bundleId in bundleIds)
    {
      int index = _bundleIndexes[bundleId];
      long actual = byBundle.TryGetValue(bundleId, out PageHit? hit) && hit.HasSnippet ? hit.MatchingPages : 0;
      int wanted = expected.MatchingPages.GetValueOrDefault(index);
      if (actual != wanted)
      {
        throw Mismatch(kind, query, user, $"the matching pages of bundle {bundleId}", actual, wanted);
      }
    }

    if (query.Required.Count > 1 && !query.IsPhrase)
    {
      HashSet<string> tokens = user.Tokens.ToHashSet(StringComparer.Ordinal);
      int visible = expected.TogetherBundles.Count(b => CanSee(_world.Bundles[b], tokens));
      VerifyOrder(bundleIds.Select(id => expected.TogetherBundles.Contains(_bundleIndexes[id])).ToList(), visible, BenchmarkRunner.PageRows);
    }
  }

  private void ReadExpected()
  {
    List<BundleQuery> queries = BundleQueryKinds.All
      .SelectMany(kind => Enumerable.Range(0, QueryWords.Rotation).Select(i => BundleQuery.For(kind, i, _words)))
      .Where(q => !q.IsBlank)
      .DistinctBy(q => q.Text)
      .ToList();
    WordPages pages = WordPages.Read(_world, _documents, queries.SelectMany(q => q.Required.Concat(q.Excluded)));
    foreach (BundleQuery query in queries)
    {
      _expected[query.Text] = pages.Match(query);
    }
  }

  // The bundles the user should find. For the filtered facets: what the document type counts add up to, which is
  // every bundle with the selected tag and an upload in the last 30 days.
  private long Expected(BundleQueryKind kind, BundleQuery query, BenchUser user, bool wholeBundles)
  {
    HashSet<string> tokens = user.Tokens.ToHashSet(StringComparer.Ordinal);
    if (kind == BundleQueryKind.FacetsFiltered)
    {
      return FilteredBundles().Count(b => CanSee(b, tokens));
    }

    if (query.IsBlank)
    {
      return _world.VisibleBundleCount(user.Tokens);
    }

    ExpectedMatches expected = _expected[query.Text];
    return (wholeBundles ? expected.Bundles : expected.PageBundles).Count(b => CanSee(_world.Bundles[b], tokens));
  }

  private List<BenchBundle> FilteredBundles()
  {
    if (_filtered is null)
    {
      SheetSearchFilters filters = OpenSearchBenchEngine.FacetRequest(QueryKind.FacetFiltered, _properties).Filters;
      string tag = _properties.TagId(0);
      _filtered = _world.Bundles
        .Where(b => DateOnly.FromDateTime(_properties.UploadedAtOf(b).UtcDateTime) >= filters.UploadedFrom && _properties.TagsOf(b).Contains(tag))
        .ToList();
    }

    return _filtered;
  }

  private bool CanSee(BenchBundle bundle, HashSet<string> tokens) => _world.EffectiveTokens(bundle).Any(tokens.Contains);

  private async Task<List<EntryRewrite>> MeasureRewritesAsync(CancellationToken ct)
  {
    List<EntryRewrite> rewrites = [];
    IEnumerable<BenchBundle> targets = RewriteSizes
      .Select(size => _world.Bundles.MinBy(b => Math.Abs(b.SheetCount - size)))
      .OfType<BenchBundle>()
      .DistinctBy(b => b.Index);
    foreach (BenchBundle bundle in targets)
    {
      IReadOnlyList<Dictionary<string, object>> documents = _documents.DocumentsOf(bundle, IndexLayout.BundleEntries);
      List<double> entry = [];
      List<double> sheet = [];
      List<double> roundTrip = [];
      for (int i = 0; i < RewriteRepeats; i++)
      {
        long started = _time.GetTimestamp();
        entry.Add(await _bundles.IndexTimedAsync([documents[0]], ct));
        roundTrip.Add(_time.GetElapsedTime(started).TotalMilliseconds);
        sheet.Add(await _bundles.IndexTimedAsync([documents[1]], ct));
      }

      rewrites.Add(new EntryRewrite(
        bundle.SheetCount,
        Encoding.UTF8.GetByteCount(OpenSearchBenchEngine.BuildBulkBody([documents[0]])),
        LatencySummary.From(entry),
        LatencySummary.From(sheet),
        LatencySummary.From(roundTrip)));
      await _output.WriteLineAsync(string.Format(CultureInfo.InvariantCulture, "  entry of {0:N0} sheets: p50 {1:N1} ms", bundle.SheetCount, rewrites[^1].Entry.P50 ?? 0));
    }

    await _bundles.CommitAsync(ct);
    return rewrites;
  }

  // A user of the pool under a new user token, so no filter cache has seen the access filter.
  private BenchUser NextUser(IReadOnlyList<BenchUser> pool, int request) =>
    pool[request % pool.Count].WithUserToken(WorldGenerator.UserToken(_world.Shape.Seed, StableHash.Purpose.RequestUser, _requestUsers++));

  private static async Task<IndexStatus> StatusAsync(OpenSearchBenchEngine engine, CancellationToken ct) =>
    await engine.StatusAsync(ct) ?? throw new InvalidOperationException($"Index {engine.IndexName} vanished.");

  private static BundlePoint Point(BundleQueryKind kind, UserProfile profile, List<(Sample Today, Sample Bundles)> samples) => new(
    kind,
    profile,
    Summary(samples, s => s.Today.FirstTook),
    Summary(samples, s => s.Today.RoundTrip),
    samples.Average(s => s.Today.Hits),
    Summary(samples, s => s.Bundles.FirstTook),
    Summary(samples, s => s.Bundles.SecondTook),
    Summary(samples, s => s.Bundles.FirstTook + s.Bundles.SecondTook),
    Summary(samples, s => s.Bundles.RoundTrip),
    samples.Average(s => s.Bundles.Hits));

  private static LatencySummary Summary(List<(Sample Today, Sample Bundles)> samples, Func<(Sample Today, Sample Bundles), double> value) =>
    LatencySummary.From(samples.Select(value).ToList());

  private static BenchmarkMismatchException Mismatch(BundleQueryKind kind, BundleQuery query, BenchUser user, string what, long actual, long expected) =>
    new(string.Format(
      CultureInfo.InvariantCulture,
      "{0} [{1}], user {2}: {3} gave {4:N0}, the generator says {5:N0}.",
      kind.Label(),
      query.Text,
      user.UserToken,
      what,
      actual,
      expected));

  private readonly record struct Sample(double FirstTook, double SecondTook, double RoundTrip, double Hits);
}