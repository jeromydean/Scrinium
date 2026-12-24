using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Engines;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.Containers.Tests;

// The SEARCH-12b benchmark engine on a real OpenSearch node: variant C must return exactly the bundles the
// generator says each user may see (a few hundred bundles, far below the cardinality precision threshold, so
// the count is exact too), and the word and facet requests must run. The tests share one index, loaded once.
public sealed class SearchBenchmarkOpenSearchTests
{
  private static readonly DataShape Shape = new() { Sheets = 5000, Users = 600, Containers = 50, VocabularySize = 1000 };
  private static readonly SemaphoreSlim Gate = new(1, 1);
  private static (OpenSearchBenchEngine Engine, BenchWorld World)? _loaded;

  private readonly OpenSearchFixture _openSearch;

  public SearchBenchmarkOpenSearchTests(OpenSearchFixture openSearch)
  {
    _openSearch = openSearch;
  }

  [ContainerFact]
  public async Task Search_EveryProfile_ReturnsExactlyTheVisibleBundles()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (OpenSearchBenchEngine engine, BenchWorld world) = await LoadedAsync(ct);
    IReadOnlyDictionary<UserProfile, IReadOnlyList<BenchUser>> pools = UserProfiles.Select(world);

    foreach (UserProfile profile in UserProfiles.All)
    {
      Assert.NotEmpty(pools[profile]);
      foreach (BenchUser user in pools[profile].Take(3))
      {
        List<string> tokens = user.Tokens.ToList();
        SelectResult result = await engine.SearchAsync(AclVariant.SheetTokens, QueryKind.All, null, tokens, world.Bundles.Count, true, RequestShape.Production, ct);

        List<string> expected = world.VisibleBundles(tokens).Select(b => b.Id.ToString("D")).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(expected.Count, result.NumFound);
        Assert.Equal(expected, result.BundleIds.Order(StringComparer.Ordinal).ToList());
      }
    }
  }

  [ContainerFact]
  public async Task Search_FacetAndWordQueries_Run()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (OpenSearchBenchEngine engine, BenchWorld world) = await LoadedAsync(ct);
    List<string> tokens = UserProfiles.Select(world)[UserProfile.Broad][0].Tokens.ToList();
    QueryWords words = QueryWords.For(world);

    SelectResult facet = await engine.SearchAsync(AclVariant.SheetTokens, QueryKind.Facet, string.Empty, tokens, 50, false, RequestShape.Production, ct);
    SelectResult common = await engine.SearchAsync(AclVariant.SheetTokens, QueryKind.CommonWord, words.QueryFor(QueryKind.CommonWord, 0), tokens, 50, false, RequestShape.Production, ct);
    SelectResult both = await engine.SearchAsync(AclVariant.SheetTokens, QueryKind.TwoWords, words.QueryFor(QueryKind.TwoWords, 0), tokens, 50, false, RequestShape.Production, ct);
    SelectResult filtered = await engine.SearchAsync(AclVariant.SheetTokens, QueryKind.FacetFiltered, string.Empty, tokens, 50, false, RequestShape.Production, ct);

    Assert.Equal(world.VisibleBundleCount(tokens), facet.NumFound);
    Assert.InRange(filtered.NumFound, 0, facet.NumFound);
    Assert.InRange(common.NumFound, 1, facet.NumFound);
    Assert.InRange(both.NumFound, 0, common.NumFound);
  }

  [ContainerFact]
  public async Task Search_EveryRequestShape_RunsAndFindsTheSameBundles()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (OpenSearchBenchEngine engine, BenchWorld world) = await LoadedAsync(ct);
    List<string> tokens = UserProfiles.Select(world)[UserProfile.Broad][0].Tokens.ToList();
    string query = QueryWords.For(world).QueryFor(QueryKind.CommonWord, 0);

    List<long> counts = [];
    foreach (RequestShape shape in RequestShapes.All)
    {
      counts.Add((await engine.SearchAsync(AclVariant.SheetTokens, QueryKind.CommonWord, query, tokens, 50, false, shape, ct)).NumFound);
    }

    Assert.Single(counts.Distinct());
    Assert.True(counts[0] > 0);
  }

  [ContainerFact]
  public async Task Status_AfterTheLoad_CountsSheetsBundlesContainersAndTheMetaDocument()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (OpenSearchBenchEngine engine, BenchWorld world) = await LoadedAsync(ct);

    IndexStatus? status = await engine.StatusAsync(ct);

    Assert.NotNull(status);
    Assert.Equal(world.TotalSheets + world.Bundles.Count + world.Containers.Count + 1, status.NumDocs);
    Assert.Equal("{}", await engine.ReadMetaAsync(ct));
  }

  private async Task<(OpenSearchBenchEngine Engine, BenchWorld World)> LoadedAsync(CancellationToken ct)
  {
    await Gate.WaitAsync(ct);
    try
    {
      if (_loaded is null)
      {
        OpenSearchTestIndex index = await _openSearch.IndexForAsync(GetType(), ct);
        OpenSearchBenchEngine engine = new(index.CreateClient(), index.Name, TimeProvider.System, new BenchProperties(Shape));
        BenchWorld world = WorldGenerator.Generate(Shape);
        await engine.PrepareAsync(ct);
        await new IndexLoader(engine, new BenchDocuments(world), TimeProvider.System, TextWriter.Null).LoadAsync(world, 4, 1000, ct);
        await engine.FinishLoadAsync(ct);
        await engine.WriteMetaAsync("{}", ct);
        _loaded = (engine, world);
      }

      return _loaded.Value;
    }
    finally
    {
      Gate.Release();
    }
  }
}