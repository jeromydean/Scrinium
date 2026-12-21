using Scrinium.Infrastructure.Search.Solr;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Solr;

namespace Scrinium.Containers.Tests;

// The SEARCH-7 benchmark's filters on a real core: for every profile, every ACL variant must return
// exactly the bundles the generator says the user may see, and an override must hide a bundle from a
// user who can see its container. The tests share one core, loaded once.
public sealed class SearchBenchmarkTests
{
  private static readonly DataShape Shape = new() { Sheets = 5000, Users = 600, Containers = 50, VocabularySize = 1000 };
  private static readonly SemaphoreSlim Gate = new(1, 1);
  private static BenchWorld? _world;

  private readonly SolrFixture _solr;

  public SearchBenchmarkTests(SolrFixture solr)
  {
    _solr = solr;
  }

  [ContainerFact]
  public async Task Filters_EveryProfileAndVariant_ReturnExactlyTheVisibleBundles()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (SolrBenchClient client, BenchWorld world) = await LoadedAsync(ct);
    IReadOnlyDictionary<UserProfile, IReadOnlyList<BenchUser>> pools = UserProfiles.Select(world);

    foreach (UserProfile profile in UserProfiles.All)
    {
      Assert.NotEmpty(pools[profile]);
      foreach (BenchUser user in pools[profile].Take(3))
      {
        foreach (AclVariant variant in AclVariants.All)
        {
          await AssertSeesExactlyAsync(client, world, variant, user.Tokens.ToList(), ct);
        }
      }
    }
  }

  [ContainerFact]
  public async Task Filters_OverriddenBundle_IsHiddenFromAUserWhoCanSeeItsContainer()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (SolrBenchClient client, BenchWorld world) = await LoadedAsync(ct);
    (BenchBundle bundle, string containerToken) = world.Bundles
      .Where(b => b.IsOverridden)
      .SelectMany(b => world.Containers[b.ContainerIndex].Tokens
        .Where(t => !b.OverrideTokens!.Contains(t) && t != WorldGenerator.AdminToken)
        .Select(t => (b, t)))
      .First();
    List<string> tokens = ["user_probe", containerToken];
    Assert.False(world.CanSee(bundle, tokens));

    foreach (AclVariant variant in AclVariants.All)
    {
      IReadOnlyList<string> seen = await AssertSeesExactlyAsync(client, world, variant, tokens, ct);
      Assert.DoesNotContain(bundle.Id.ToString("D"), seen);
      Assert.NotEmpty(seen);
    }
  }

  [ContainerFact]
  public async Task Filters_FacetAndWordQueries_RunForEveryVariant()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (SolrBenchClient client, BenchWorld world) = await LoadedAsync(ct);
    BenchUser user = UserProfiles.Select(world)[UserProfile.Broad][0];
    QueryWords words = QueryWords.For(world);

    foreach (AclVariant variant in AclVariants.All)
    {
      AclFilter filter = AclFilters.Build(variant, world, user.Tokens.ToList())!;
      SelectResult facet = await client.SelectAsync(BenchRequests.SelectUrl(QueryKind.Facet, "", filter), false, ct);
      SelectResult common = await client.SelectAsync(BenchRequests.SelectUrl(QueryKind.CommonWord, words.QueryFor(QueryKind.CommonWord, 0), filter), false, ct);
      SelectResult both = await client.SelectAsync(BenchRequests.SelectUrl(QueryKind.TwoWords, words.QueryFor(QueryKind.TwoWords, 0), filter), false, ct);

      Assert.Equal(world.VisibleBundleCount(user.Tokens), facet.NumFound);
      Assert.InRange(common.NumFound, 1, facet.NumFound);
      Assert.InRange(both.NumFound, 0, common.NumFound);
    }
  }

  private static async Task<IReadOnlyList<string>> AssertSeesExactlyAsync(SolrBenchClient client, BenchWorld world, AclVariant variant, List<string> tokens, CancellationToken ct)
  {
    AclFilter filter = AclFilters.Build(variant, world, tokens)!;
    SelectResult result = await client.SelectAsync(BenchRequests.SelectUrl(QueryKind.All, "", filter, world.Bundles.Count), true, ct);

    List<string> expected = world.VisibleBundles(tokens).Select(b => b.Id.ToString("D")).Order(StringComparer.Ordinal).ToList();
    Assert.Equal(expected.Count, result.NumFound);
    Assert.Equal(expected, result.BundleIds.Order(StringComparer.Ordinal).ToList());
    return result.BundleIds;
  }

  private async Task<(SolrBenchClient Client, BenchWorld World)> LoadedAsync(CancellationToken ct)
  {
    SolrTestCore core = await _solr.CoreForAsync(GetType(), ct);
    HttpClient solrRoot = new() { BaseAddress = new Uri(core.CoreUrl, "../") };
    SolrBenchClient client = new(solrRoot, core.Name, TimeProvider.System);

    await Gate.WaitAsync(ct);
    try
    {
      if (_world is null)
      {
        BenchWorld world = WorldGenerator.Generate(Shape);
        using (HttpClient coreClient = core.CreateClient())
        {
          await new SolrSchemaInitializer(coreClient).EnsureSchemaAsync(ct);
          await new SolrSchemaInitializer(coreClient, BenchSchema.Model).EnsureSchemaAsync(ct);
        }

        await new IndexLoader(client, new BenchDocuments(world), TimeProvider.System, TextWriter.Null).LoadAsync(world, 4, 1000, ct);
        _world = world;
      }

      return (client, _world);
    }
    finally
    {
      Gate.Release();
    }
  }
}