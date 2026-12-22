using System.Globalization;
using System.Runtime.InteropServices;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Engines;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>
/// The run phase: for each variant, empties the engine's caches, measures every query kind for every
/// profile with distinct users and with one repeated user, runs the load, compares the request shapes
/// of SEARCH-17 and SEARCH-22, then measures what ACL changes cost. Every empty search's hit count is checked against the generator, within the engine's
/// <see cref="IBenchEngine.CountTolerance"/>.
/// </summary>
public sealed class BenchmarkRunner
{
  /// <summary>Rows a page, as the API asks for.</summary>
  public const int PageRows = 50;

  private readonly IBenchEngine _client;
  private readonly BenchWorld _world;
  private readonly IndexLoader _loader;
  private readonly BenchDocuments _documents;
  private readonly RunSettings _settings;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;
  private readonly QueryWords _words;
  private long _requestUsers;
  private int _checks;
  private double _maxCountError;
  private readonly object _errorGate = new();

  /// <summary>Creates the runner.</summary>
  public BenchmarkRunner(IBenchEngine client, BenchWorld world, IndexLoader loader, BenchDocuments documents, RunSettings settings, TimeProvider time, TextWriter output)
  {
    ArgumentNullException.ThrowIfNull(client);
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(loader);
    ArgumentNullException.ThrowIfNull(documents);
    ArgumentNullException.ThrowIfNull(settings);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(output);
    _client = client;
    _world = world;
    _loader = loader;
    _documents = documents;
    _settings = settings;
    _time = time;
    _output = output;
    _words = QueryWords.For(world);
  }

  /// <summary>Runs every measurement.</summary>
  /// <exception cref="BenchmarkMismatchException">A variant returned the wrong hit count.</exception>
  public async Task<RunResults> RunAsync(BenchMeta generation, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(generation);
    long started = _time.GetTimestamp();

    IReadOnlyDictionary<UserProfile, IReadOnlyList<BenchUser>> pools = UserProfiles.Select(_world);
    List<UserProfile> profiles = UserProfiles.All.Where(p => pools[p].Count > 0).ToList();
    foreach (UserProfile missing in UserProfiles.All.Except(profiles))
    {
      await _output.WriteLineAsync($"No generated user falls in the {missing.Label()} profile; it is left out.");
    }

    List<PointResult> points = [];
    List<LoadResult> loads = [];
    List<(AclVariant, long)> heap = [];
    foreach (AclVariant variant in _settings.Variants)
    {
      await _output.WriteLineAsync($"Variant {variant.Label()}: emptying {_client.Name}'s caches");
      await _client.ClearCachesAsync(ct);

      foreach (QueryKind kind in QueryKinds.All)
      {
        for (int i = 0; i < _settings.Warmup; i++)
        {
          UserProfile profile = profiles[i % profiles.Count];
          await MeasureAsync(variant, kind, NextUser(pools[profile], i), i, ct);
        }

        foreach (UserProfile profile in profiles)
        {
          List<SelectResult> results = [];
          for (int i = 0; i < _settings.Requests; i++)
          {
            results.Add(await MeasureAsync(variant, kind, NextUser(pools[profile], i), i, ct));
          }

          points.Add(Point(variant, profile, kind, Scenario.DistinctUsers, results));
          await _output.WriteLineAsync(Describe(points[^1]));
        }
      }

      foreach (UserProfile profile in profiles)
      {
        foreach (QueryKind kind in QueryKinds.All)
        {
          BenchUser user = NextUser(pools[profile], 0);
          await MeasureAsync(variant, kind, user, 0, ct);
          List<SelectResult> results = [];
          for (int i = 1; i <= _settings.SameUserRepeats; i++)
          {
            results.Add(await MeasureAsync(variant, kind, user, i, ct));
          }

          points.Add(Point(variant, profile, kind, Scenario.SameUser, results));
          await _output.WriteLineAsync(Describe(points[^1]));
        }
      }

      foreach (UserProfile profile in profiles)
      {
        loads.Add(await LoadAsync(variant, profile, pools[profile], ct));
        LoadResult load = loads[^1];
        await _output.WriteLineAsync(string.Format(
          CultureInfo.InvariantCulture,
          "  load {0}: {1:N0} requests, {2:N1}/s, p95 {3:N0} ms",
          profile.Label(),
          load.Requests,
          load.RequestsPerSecond,
          load.RoundTrip.P95 ?? 0));
      }

      heap.Add((variant, (await _client.SystemInfoAsync(ct)).HeapUsedBytes));
    }

    List<ShapePoint> shapePoints = await MeasureShapesAsync(pools, profiles, ct);
    List<AclChangeResult> aclChanges = await MeasureAclChangesAsync(ct);

    EngineSystemInfo system = await _client.SystemInfoAsync(ct);
    IndexStatus index = await _client.StatusAsync(ct) ?? throw new InvalidOperationException($"Index {_client.IndexName} vanished.");
    return new RunResults
    {
      Engine = _client.Name,
      EngineSettings = await _client.SettingsNoteAsync(ct),
      CountTolerance = _client.CountTolerance,
      MaxCountError = _maxCountError,
      Machine = new MachineInfo(RuntimeInformation.OSDescription, Environment.ProcessorCount, system.Version, system.Processors, system.PhysicalMemoryBytes, system.HeapMaxBytes),
      Generation = generation,
      Bundles = _world.Bundles.Count,
      OverriddenBundles = _world.OverriddenBundleCount,
      Index = index,
      Settings = _settings,
      Profiles = UserProfiles.All.Select(p => Info(p, pools[p])).ToList(),
      Words =
      [
        ("common", _world.Vocabulary.Words[_words.CommonRanks[0]], _words.MeanSheetShare(_words.CommonRanks)),
        ("rare", _world.Vocabulary.Words[_words.RareRanks[0]], _words.MeanSheetShare(_words.RareRanks)),
        ("second word of the AND query", _world.Vocabulary.Words[_words.SecondRanks[0]], _words.MeanSheetShare(_words.SecondRanks)),
      ],
      Points = points,
      ShapePoints = shapePoints,
      Loads = loads,
      AclChanges = aclChanges,
      Heap = heap,
      CorrectnessChecks = _checks,
      FinishedAt = _time.GetUtcNow(),
      Duration = _time.GetElapsedTime(started),
    };
  }

  /// <summary>Checks a hit count against the generator.</summary>
  /// <exception cref="BenchmarkMismatchException">The counts differ.</exception>
  public static void Verify(AclVariant variant, QueryKind kind, BenchUser user, long expected, long actual) =>
    Verify(variant, kind, user, expected, actual, 0);

  /// <summary>
  /// Checks a hit count against the generator, allowing it to be off by <paramref name="tolerance"/> of
  /// the expected count (0: exact), and returns how far off it is, as a share of the expected count.
  /// </summary>
  /// <exception cref="BenchmarkMismatchException">The count is further off than allowed.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative.</exception>
  public static double Verify(AclVariant variant, QueryKind kind, BenchUser user, long expected, long actual, double tolerance)
  {
    ArgumentNullException.ThrowIfNull(user);
    ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
    double error = expected == 0 ? (actual == 0 ? 0 : 1) : (actual - expected) / (double)expected;
    if (expected != actual && Math.Abs(error) > tolerance)
    {
      throw new BenchmarkMismatchException(string.Format(
        CultureInfo.InvariantCulture,
        "Variant {0}, {1}: user {2} ({3}) got {4:N0} bundles, the generator says {5:N0}.",
        variant.Label(),
        kind.Label(),
        user.UserToken,
        string.Join(" ", user.Tokens.Skip(1)),
        actual,
        expected));
    }

    return error;
  }

  /// <summary>
  /// The order the shapes run in for request <paramref name="request"/>: all of them, starting one further
  /// each request, so no shape always runs first (with the caches coldest) or last.
  /// </summary>
  public static IReadOnlyList<RequestShape> ShapeOrder(int request)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(request);
    int count = RequestShapes.All.Count;
    return Enumerable.Range(0, count).Select(i => RequestShapes.All[(request + i) % count]).ToList();
  }

  // Each request of a data point runs every shape for distinct users, in turn (ShapeOrder).
  private async Task<List<ShapePoint>> MeasureShapesAsync(IReadOnlyDictionary<UserProfile, IReadOnlyList<BenchUser>> pools, List<UserProfile> profiles, CancellationToken ct)
  {
    AclVariant variant = _settings.Variants[0];
    await _output.WriteLineAsync("Request shapes (SEARCH-17, SEARCH-22): " + string.Join(", ", RequestShapes.All.Select(s => s.Label())));
    List<ShapePoint> points = [];
    foreach (QueryKind kind in RequestShapes.Kinds)
    {
      for (int i = 0; i < _settings.Warmup; i++)
      {
        UserProfile profile = profiles[i % profiles.Count];
        foreach (RequestShape shape in ShapeOrder(i))
        {
          await MeasureAsync(variant, kind, NextUser(pools[profile], i), i, shape, ct);
        }
      }

      foreach (UserProfile profile in profiles)
      {
        Dictionary<RequestShape, List<SelectResult>> results = RequestShapes.All.ToDictionary(s => s, _ => new List<SelectResult>());
        for (int i = 0; i < _settings.Requests; i++)
        {
          foreach (RequestShape shape in ShapeOrder(i))
          {
            results[shape].Add(await MeasureAsync(variant, kind, NextUser(pools[profile], i), i, shape, ct));
          }
        }

        foreach (RequestShape shape in RequestShapes.All)
        {
          List<SelectResult> measured = results[shape];
          points.Add(new ShapePoint(
            shape,
            profile,
            kind,
            LatencySummary.From(measured.Select(r => (double)r.QTimeMs).ToList()),
            LatencySummary.From(measured.Select(r => r.RoundTripMs).ToList()),
            measured.Count == 0 ? 0 : measured.Average(r => (double)r.NumFound)));
          ShapePoint point = points[^1];
          await _output.WriteLineAsync(string.Format(
            CultureInfo.InvariantCulture,
            "  {0} | {1} | {2}: QTime p50 {3:N0} ms, p95 {4:N0} ms",
            kind.Label(),
            profile.Label(),
            shape.Label(),
            point.QTime.P50 ?? 0,
            point.QTime.P95 ?? 0));
        }
      }
    }

    return points;
  }

  // A user of the pool under a new user token: a distinct user, so a filter the cache hasn't seen.
  private BenchUser NextUser(IReadOnlyList<BenchUser> pool, int request)
  {
    long number = Interlocked.Increment(ref _requestUsers);
    return pool[request % pool.Count].WithUserToken(WorldGenerator.UserToken(_world.Shape.Seed, StableHash.Purpose.RequestUser, number));
  }

  private async Task<SelectResult> MeasureAsync(AclVariant variant, QueryKind kind, BenchUser user, int request, CancellationToken ct) =>
    await MeasureAsync(variant, kind, user, request, RequestShape.Production, ct);

  private async Task<SelectResult> MeasureAsync(AclVariant variant, QueryKind kind, BenchUser user, int request, RequestShape shape, CancellationToken ct)
  {
    SelectResult result = await _client.SearchAsync(variant, kind, _words.QueryFor(kind, request), user.Tokens.ToList(), PageRows, false, shape, ct);
    if (kind.MatchesEverything())
    {
      double error = Verify(variant, kind, user, _world.VisibleBundleCount(user.Tokens), result.NumFound, _client.CountTolerance);
      Interlocked.Increment(ref _checks);
      lock (_errorGate)
      {
        _maxCountError = Math.Max(_maxCountError, Math.Abs(error));
      }
    }

    return result;
  }

  private async Task<LoadResult> LoadAsync(AclVariant variant, UserProfile profile, IReadOnlyList<BenchUser> pool, CancellationToken ct)
  {
    List<SelectResult> results = [];
    object gate = new();
    int next = 0;
    long started = _time.GetTimestamp();
    TimeSpan duration = TimeSpan.FromSeconds(_settings.LoadSeconds);

    async Task ClientAsync()
    {
      while (_time.GetElapsedTime(started) < duration)
      {
        int request = Interlocked.Increment(ref next);
        QueryKind kind = QueryKinds.All[request % QueryKinds.All.Count];
        SelectResult result = await MeasureAsync(variant, kind, NextUser(pool, request), request, ct);
        lock (gate)
        {
          results.Add(result);
        }
      }
    }

    await Task.WhenAll(Enumerable.Range(0, _settings.LoadClients).Select(_ => ClientAsync()));
    double seconds = _time.GetElapsedTime(started).TotalSeconds;
    return new LoadResult(
      variant,
      profile,
      _settings.LoadClients,
      seconds,
      results.Count,
      LatencySummary.From(results.Select(r => r.RoundTripMs).ToList()),
      LatencySummary.From(results.Select(r => (double)r.QTimeMs).ToList()));
  }

  private async Task<List<AclChangeResult>> MeasureAclChangesAsync(CancellationToken ct)
  {
    List<AclChangeResult> results = [];
    List<BenchContainer> bySize = _world.Containers.OrderBy(c => _world.BundlesIn(c.Index).Count).ThenBy(c => c.Index).ToList();
    List<BenchBundle> bundlesBySize = _world.Bundles.OrderBy(b => b.SheetCount).ThenBy(b => b.Index).ToList();
    (string, BenchContainer)[] containers =
    [
      ("median container", bySize[bySize.Count / 2]),
      ("largest container", bySize[^1]),
    ];
    (string, BenchBundle)[] bundles =
    [
      ("median bundle", bundlesBySize[bundlesBySize.Count / 2]),
      ("largest bundle", bundlesBySize[^1]),
    ];

    foreach ((string name, BenchContainer container) in containers)
    {
      List<BenchBundle> plain = _world.BundlesIn(container.Index).Select(i => _world.Bundles[i]).Where(b => !b.IsOverridden).ToList();
      string target = string.Format(CultureInfo.InvariantCulture, "{0} ({1:N0} bundles, {2:N0} sheets)", name, plain.Count, plain.Sum(b => (long)b.SheetCount));
      foreach (AclVariant variant in _settings.Variants)
      {
        IEnumerable<Dictionary<string, object>>? documents = variant switch
        {
          AclVariant.BundleJoin => plain.Select(_documents.BundleDocument),
          AclVariant.ContainerIds or AclVariant.ContainerIdsCached => null,
          AclVariant.SheetTokens or AclVariant.SheetTokensCached => plain.SelectMany(_documents.SheetsOf),
          AclVariant.ContainerJoin => [BenchDocuments.ContainerDocument(container)],
          _ => throw new InvalidOperationException("Unknown variant."),
        };
        results.Add(await ReindexAsync("Container ACL", target, variant, documents, ct));
      }
    }

    foreach ((string name, BenchBundle bundle) in bundles)
    {
      string target = string.Format(CultureInfo.InvariantCulture, "{0} ({1:N0} sheets)", name, bundle.SheetCount);
      foreach (AclVariant variant in _settings.Variants)
      {
        IEnumerable<Dictionary<string, object>> documents = variant == AclVariant.BundleJoin
          ? [_documents.BundleDocument(bundle)]
          : _documents.SheetsOf(bundle);
        results.Add(await ReindexAsync("One bundle's override", target, variant, documents, ct));
      }
    }

    return results;
  }

  private async Task<AclChangeResult> ReindexAsync(string change, string target, AclVariant variant, IEnumerable<Dictionary<string, object>>? documents, CancellationToken ct)
  {
    if (documents is null)
    {
      return new AclChangeResult(change, target, variant, 0, 0);
    }

    long started = _time.GetTimestamp();
    long count = await _loader.ReindexAsync(documents, _settings.Parallelism, _settings.BatchSize, ct);
    AclChangeResult result = new(change, target, variant, count, _time.GetElapsedTime(started).TotalSeconds);
    await _output.WriteLineAsync(string.Format(CultureInfo.InvariantCulture, "  {0}, {1}, {2}: {3:N0} documents, {4:N1} s", change, target, variant.Letter(), count, result.Seconds));
    return result;
  }

  private ProfileInfo Info(UserProfile profile, IReadOnlyList<BenchUser> pool)
  {
    if (pool.Count == 0)
    {
      return new ProfileInfo(profile, 0, 0, 0, 0);
    }

    double[] shares = pool.Select(u => _world.VisibleShare(u.Tokens)).ToArray();
    return new ProfileInfo(profile, pool.Count, shares.Min(), shares.Average(), shares.Max());
  }

  private static PointResult Point(AclVariant variant, UserProfile profile, QueryKind kind, Scenario scenario, List<SelectResult> results) =>
    new(
      variant,
      profile,
      kind,
      scenario,
      LatencySummary.From(results.Select(r => (double)r.QTimeMs).ToList()),
      LatencySummary.From(results.Select(r => r.RoundTripMs).ToList()),
      results.Count == 0 ? 0 : results.Average(r => (double)r.NumFound));

  private static string Describe(PointResult point) => string.Format(
    CultureInfo.InvariantCulture,
    "  {0} | {1} | {2} | {3}: QTime p50 {4:N0} ms, p95 {5:N0} ms; {6:N0} hits",
    point.Variant.Letter(),
    point.Kind.Label(),
    point.Profile.Label(),
    point.Scenario == Scenario.DistinctUsers ? "distinct users" : "same user",
    point.QTime.P50 ?? 0,
    point.QTime.P95 ?? 0,
    point.MeanHits);
}