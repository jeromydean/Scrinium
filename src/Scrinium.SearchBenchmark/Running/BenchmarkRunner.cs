using System.Globalization;
using System.Runtime.InteropServices;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Solr;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>
/// The run phase: for each variant, reloads the core (empty caches), measures every query kind for
/// every profile with distinct users and with one repeated user, runs the load, then measures what ACL
/// changes cost. Every empty search's hit count is checked against the generator.
/// </summary>
public sealed class BenchmarkRunner
{
  private const int ReadyAttempts = 120;
  private static readonly TimeSpan ReadyDelay = TimeSpan.FromSeconds(1);

  private readonly SolrBenchClient _client;
  private readonly BenchWorld _world;
  private readonly IndexLoader _loader;
  private readonly BenchDocuments _documents;
  private readonly RunSettings _settings;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;
  private readonly QueryWords _words;
  private long _requestUsers;
  private int _checks;

  /// <summary>Creates the runner.</summary>
  public BenchmarkRunner(SolrBenchClient client, BenchWorld world, IndexLoader loader, BenchDocuments documents, RunSettings settings, TimeProvider time, TextWriter output)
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
      await _output.WriteLineAsync($"Variant {variant.Label()}: reloading the core");
      await ReloadAsync(ct);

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

    List<AclChangeResult> aclChanges = await MeasureAclChangesAsync(ct);

    SolrSystemInfo system = await _client.SystemInfoAsync(ct);
    CoreStatus index = await _client.StatusAsync(ct) ?? throw new InvalidOperationException($"Core {_client.Core} vanished.");
    return new RunResults
    {
      Machine = new MachineInfo(RuntimeInformation.OSDescription, Environment.ProcessorCount, system.SolrVersion, system.Processors, system.PhysicalMemoryBytes, system.HeapMaxBytes),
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
  public static void Verify(AclVariant variant, QueryKind kind, BenchUser user, long expected, long actual)
  {
    ArgumentNullException.ThrowIfNull(user);
    if (expected != actual)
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
  }

  private async Task ReloadAsync(CancellationToken ct)
  {
    await _client.ReloadAsync(ct);
    for (int attempt = 0; attempt < ReadyAttempts; attempt++)
    {
      try
      {
        await _client.SelectAsync(BenchUrls.Build("select", BenchUrls.Param("q", "*:*"), BenchUrls.Param("rows", "0"), BenchUrls.Param("wt", "json")), false, ct);
        return;
      }
      catch (HttpRequestException)
      {
        await Task.Delay(ReadyDelay, _time, ct);
      }
    }

    throw new InvalidOperationException($"Core {_client.Core} did not answer after the reload.");
  }

  // A user of the pool under a new user token: a distinct user, so a filter the cache hasn't seen.
  private BenchUser NextUser(IReadOnlyList<BenchUser> pool, int request)
  {
    long number = Interlocked.Increment(ref _requestUsers);
    return pool[request % pool.Count].WithUserToken(WorldGenerator.UserToken(_world.Shape.Seed, StableHash.Purpose.RequestUser, number));
  }

  private async Task<SelectResult> MeasureAsync(AclVariant variant, QueryKind kind, BenchUser user, int request, CancellationToken ct)
  {
    AclFilter filter = AclFilters.Build(variant, _world, user.Tokens.ToList())
      ?? throw new InvalidOperationException("A generated user has no tokens.");
    SelectResult result = await _client.SelectAsync(BenchRequests.SelectUrl(kind, _words.QueryFor(kind, request), filter), false, ct);
    if (kind.MatchesEverything())
    {
      Verify(variant, kind, user, _world.VisibleBundleCount(user.Tokens), result.NumFound);
      Interlocked.Increment(ref _checks);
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