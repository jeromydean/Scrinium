using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Containers.Tests;

// "Documents like this one" (SEARCH-19) on a real node: more_like_this reads the bundle's routed sheet documents
// through the alias, keeps the caller's access filter and leaves the bundle itself out. Own index per class, own
// token and own words per test.
public sealed class OpenSearchSimilarTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly OpenSearchFixture _openSearch;
  private readonly string _token = "user_similar-" + Guid.NewGuid().ToString("N")[..12];
  private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
  private string _index = string.Empty;

  public OpenSearchSimilarTests(OpenSearchFixture openSearch)
  {
    _openSearch = openSearch;
  }

  [ContainerFact]
  public async Task FindSimilarAsync_SharedWords_FindsTheLikeBundleNotTheUnrelatedOneNorItself()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      Indexed source = Create([_token], Words("harbor", "lease", "tenant", "premises"), "Second page " + Words("landlord", "rent"));
      Indexed like = Create([_token], Words("harbor", "lease", "tenant", "landlord"), "Page " + Words("premises", "rent"));
      Indexed unrelated = Create([_token], Words("glacier", "turbine", "voltage", "meadow"), Words("orchard", "pigment"));
      await IndexAsync(client, service, ct, source, like, unrelated);

      SheetSearchResult result = await service.FindSimilarAsync(Request(source), [_token], ct);

      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(like.Bundle.Id, hit.BundleId);
      Assert.Equal(1, result.Total);
    }
  }

  [ContainerFact]
  public async Task FindSimilarAsync_LikeBundleOfAnotherToken_IsLeftOut()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      string otherToken = _token + "-other";
      Indexed source = Create([_token, otherToken], Words("invoice", "freight", "pallet", "customs"), Words("tariff", "carrier"));
      Indexed theirs = Create([otherToken], Words("invoice", "freight", "pallet", "customs"), Words("tariff", "carrier"));
      Indexed mine = Create([_token], Words("invoice", "freight", "pallet", "tariff"), Words("customs", "carrier"));
      await IndexAsync(client, service, ct, source, theirs, mine);

      SheetSearchResult result = await service.FindSimilarAsync(Request(source), [_token], ct);

      Assert.Equal(mine.Bundle.Id, Assert.Single(result.Hits).BundleId);
    }
  }

  [ContainerFact]
  public async Task FindSimilarAsync_ManyLikeBundles_ReturnsOneHitPerBundleUpToTheLimit()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      Indexed source = Create([_token], Words("quarterly", "audit", "ledger", "reconcile"), Words("auditor", "ledger"));
      Indexed[] likes = Enumerable.Range(0, 4)
        .Select(_ => Create([_token], Words("quarterly", "audit", "ledger", "reconcile"), Words("auditor", "ledger")))
        .ToArray();
      await IndexAsync(client, service, ct, [source, .. likes]);

      SheetSearchResult result = await service.FindSimilarAsync(Request(source) with { Limit = 3 }, [_token], ct);

      Assert.Equal(3, result.Hits.Count);
      Assert.Equal(3, result.Hits.Select(h => h.BundleId).Distinct().Count());
      Assert.All(result.Hits, h => Assert.Contains(likes, l => l.Bundle.Id == h.BundleId));
    }
  }

  [ContainerFact]
  public async Task FindSimilarAsync_SheetsNotInTheIndex_ReturnsNothing()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      Indexed other = Create([_token], Words("compass", "sextant"), Words("chart"));
      await IndexAsync(client, service, ct, other);

      SheetSearchResult result = await service.FindSimilarAsync(
        new SimilarSearchRequest(Identity.FromGuid(Guid.NewGuid()), [Identity.FromGuid(Guid.NewGuid())], 10), [_token], ct);

      Assert.Empty(result.Hits);
    }
  }

  // The words with this test's tag, so other tests' bundles never share them: "harbor1a2b3c4d lease1a2b3c4d".
  private string Words(params string[] words) => string.Join(' ', words.Select(w => w + _tag));

  private static SimilarSearchRequest Request(Indexed source) =>
    new(source.Bundle.Id, source.Sheets.Select(s => s.Id).ToList(), 10);

  private async Task IndexAsync(HttpClient client, OpenSearchSearchService service, CancellationToken ct, params Indexed[] bundles)
  {
    await service.UpdateAsync(new SearchIndexBatch([.. bundles.SelectMany(b => b.Entries)], [], []), ct);
    using (HttpResponseMessage response = await client.PostAsync(Uri.EscapeDataString(_index) + "/_refresh", null, ct))
    {
      response.EnsureSuccessStatusCode();
    }
  }

  private async Task<HttpClient> ClientAsync(CancellationToken ct)
  {
    OpenSearchTestIndex index = await _openSearch.IndexForAsync(GetType(), ct);
    _index = index.Name;
    HttpClient client = index.CreateClient();
    try
    {
      await new OpenSearchIndexInitializer(client, _index, TimeProvider.System).EnsureSchemaAsync(ct);
      return client;
    }
    catch
    {
      client.Dispose();
      throw;
    }
  }

  private static Indexed Create(string[] tokens, params string[] pageTexts)
  {
    long number = Random.Shared.NextInt64(1, 10_000_000);
    SourceFile file = SourceFile.CreateOriginal(
      Identity.FromGuid(Guid.NewGuid()), "blob", "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, new string('a', SourceFile.ContentHashLength), pageTexts.Length);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, UploadedAt, TestPrincipals.Alice);
    bundle.SetAccess(AccessEntry.ForTokens(tokens, AccessLevel.Manage, AclSource.Person));
    List<Sheet> sheets = [];
    List<SheetIndexEntry> entries = [];
    long position = SheetPositions.First;
    for (int i = 0; i < pageTexts.Length; i++)
    {
      Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, file.Id, i, UploadedAt, TestPrincipals.Alice);
      sheet.SetPageText(pageTexts[i], PageTextSource.TextLayer);
      sheets.Add(sheet);
      entries.Add(new SheetIndexEntry(sheet, number, file, [], bundle.AllowedAccessTokens));
      position = SheetPositions.After(position);
    }

    return new Indexed(bundle, sheets, entries);
  }

  private sealed record Indexed(Bundle Bundle, IReadOnlyList<Sheet> Sheets, IReadOnlyList<SheetIndexEntry> Entries);
}