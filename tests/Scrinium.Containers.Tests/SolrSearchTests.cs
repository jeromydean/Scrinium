using System.Text.Json;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Containers.Tests;

// SolrSearchService on a real core: the join on bundle ACLs, the collapse to bundles and highlighting.
// The tests share a core and run one after another; each uses its own token and its own word, so a
// search sees only its own sheets.
public sealed class SolrSearchTests
{
  private static readonly TimeSpan CommitWait = TimeSpan.FromSeconds(10);
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private readonly SolrFixture _solr;
  private readonly string _token = "user_test-" + Guid.NewGuid().ToString("N")[..12];
  private readonly string _word = "synthword" + Guid.NewGuid().ToString("N")[..12];

  public SolrSearchTests(SolrFixture solr)
  {
    _solr = solr;
  }

  [ContainerFact]
  public async Task UpdateAsync_BundleAndSheets_SearchFindsTheBundleByALaterSheetsText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "First page of Synthetic Document 1", "Second page mentions " + _word);

      await service.UpdateAsync(bundle.Batch, ct);

      SheetSearchResult result = await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);
      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(bundle.Bundle.Id, hit.BundleId);
      Assert.Equal(bundle.Second.Id, hit.SheetId);
      Assert.Equal(bundle.Second.Position, hit.Position);
      Assert.Equal(bundle.Bundle.DocumentNumber, hit.DocumentNumber);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_OcrText_SearchFindsTheSheetByAWordAndStoresTextSourceOcr()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "Scanned letter", "Scanned page reads " + _word, PageTextSource.Ocr);

      await service.UpdateAsync(bundle.Batch, ct);

      SheetSearchResult result = await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);
      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(bundle.Second.Id, hit.SheetId);
      Assert.Contains(hit.Snippet ?? [], part => part.Match && part.Text.Contains(_word, StringComparison.OrdinalIgnoreCase));
      string id = Uri.EscapeDataString(SolrDocumentIds.ForSheet(bundle.Bundle.Id, bundle.Second.Id));
      using (JsonDocument doc = JsonDocument.Parse(await client.GetStringAsync("get?id=" + id + "&fl=text_source&wt=json", ct)))
      {
        Assert.Equal("ocr", doc.RootElement.GetProperty("doc").GetProperty("text_source").GetString());
      }
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_Tokens_ReturnsOnlyBundlesWhoseAclHasOne()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      string otherToken = _token + "-other";
      TestBundle mine = TestBundle.Create([_token], "Page about " + _word, "More");
      TestBundle theirs = TestBundle.Create([otherToken], "Page about " + _word, "More");
      await service.UpdateAsync(Merge(mine, theirs), ct);
      await SearchUntilAsync(service, _word, [_token, otherToken], r => r.Total == 2, ct);

      SheetSearchResult mineOnly = await service.SearchSheetsAsync(Request(_word), [_token], ct);
      SheetSearchResult none = await service.SearchSheetsAsync(Request(_word), [_token + "-nobody"], ct);

      Assert.Equal(mine.Bundle.Id, Assert.Single(mineOnly.Hits).BundleId);
      Assert.Equal(0, none.Total);
      Assert.Empty(none.Hits);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_AclChangedOnTheBundleDocumentOnly_SheetsFollowTheNewTokens()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      string newToken = _token + "-new";
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "More");
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      // Only the bundle document is rewritten; the sheet documents carry no tokens.
      bundle.Bundle.SetAllowedAccessTokens([newToken]);
      await service.UpdateAsync(new SearchIndexBatch([], [bundle.Bundle], [], []), ct);

      await SearchUntilAsync(service, _word, [newToken], r => r.Total == 1, ct);
      SheetSearchResult oldToken = await service.SearchSheetsAsync(Request(_word), [_token], ct);
      Assert.Equal(0, oldToken.Total);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_SeveralSheetsOfABundleMatchEqually_ReturnsTheBundleOnceByItsFirstSheet()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "Page about " + _word);
      await service.UpdateAsync(bundle.Batch, ct);

      SheetSearchResult result = await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      Assert.Equal(bundle.First.Id, Assert.Single(result.Hits).SheetId);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_SheetDelete_RemovesTheSheetFromResults()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "First page", "Second page with " + _word);
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      await service.UpdateAsync(new SearchIndexBatch([], [], [new SheetDocumentKey(bundle.Bundle.Id, bundle.Second.Id)], []), ct);

      await SearchUntilAsync(service, _word, [_token], r => r.Total == 0, ct);
      // The bundle document itself is never a hit: only the first sheet is left.
      SheetSearchResult firstStillThere = await service.SearchSheetsAsync(Request(string.Empty), [_token], ct);
      Assert.Equal(bundle.First.Id, Assert.Single(firstStillThere.Hits).SheetId);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_BundleDelete_HidesItsSheets()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "More");
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      await service.UpdateAsync(new SearchIndexBatch([], [], [], [bundle.Bundle.Id]), ct);

      await SearchUntilAsync(service, _word, [_token], r => r.Total == 0, ct);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_SheetMovedToAnotherBundle_IsFoundOnceUnderItsNewBundle()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle source = TestBundle.Create([_token], "First page", "Second page with " + _word);
      TestBundle target = TestBundle.Create([_token], "Other first page", "Other second page");
      await service.UpdateAsync(Merge(source, target), ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1 && r.Hits[0].BundleId == source.Bundle.Id, ct);

      // What the consumer sends for a move: the sheet under its new bundle, and its old document deleted.
      Identity oldBundleId = source.Second.BundleId;
      source.Second.MoveTo(target.Bundle.Id, target.Second.Position + SheetPositions.Step);
      SheetIndexEntry moved = new(source.Second, target.Bundle.DocumentNumber, source.File, []);
      await service.UpdateAsync(new SearchIndexBatch([moved], [], [new SheetDocumentKey(oldBundleId, source.Second.Id)], []), ct);

      SheetSearchResult result = await SearchUntilAsync(service, _word, [_token], r => r.Total == 1 && r.Hits[0].BundleId == target.Bundle.Id, ct);
      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(source.Second.Id, hit.SheetId);
      Assert.Equal(target.Bundle.DocumentNumber, hit.DocumentNumber);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_WordInPageText_ReturnsASnippetWithTheMatchMarked()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "The synthetic invoice says " + _word + " near the end.", "Other page");
      await service.UpdateAsync(bundle.Batch, ct);

      SheetSearchResult result = await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      IReadOnlyList<SearchSnippetPart>? snippet = Assert.Single(result.Hits).Snippet;
      Assert.NotNull(snippet);
      Assert.Contains(new SearchSnippetPart(_word, true), snippet);
      Assert.Contains(snippet, p => !p.Match && p.Text.Contains("synthetic invoice", StringComparison.Ordinal));
    }
  }

  [ContainerFact]
  public async Task ResetAsync_IndexedCore_EmptiesTheCore()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "More");
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      await new SolrSchemaInitializer(client).ResetAsync(ct);

      // The reset commits, so the core is empty at once, not after commitWithin.
      using (JsonDocument doc = JsonDocument.Parse(await client.GetStringAsync("select?q=*:*&rows=0&wt=json", ct)))
      {
        Assert.Equal(0, doc.RootElement.GetProperty("response").GetProperty("numFound").GetInt64());
      }
    }
  }

  private static SheetSearchRequest Request(string query) => new(query, 0, 20, SheetSearchFilters.None);

  private static async Task<SheetSearchResult> SearchUntilAsync(
    SolrSearchService service, string query, string[] tokens, Func<SheetSearchResult, bool> done, CancellationToken ct)
  {
    SheetSearchResult result = SheetSearchResult.Empty;
    bool reached = await Poll.UntilAsync(
      async () =>
      {
        result = await service.SearchSheetsAsync(Request(query), tokens, ct);
        return done(result);
      },
      CommitWait,
      ct);
    Assert.True(reached, "Search for '" + query + "' still returns " + result.Total + " after " + CommitWait.TotalSeconds + " s.");
    return result;
  }

  // The class's core with the application's schema (EnsureSchemaAsync changes nothing after the first call).
  private async Task<HttpClient> ClientAsync(CancellationToken ct)
  {
    SolrTestCore core = await _solr.CoreForAsync(GetType(), ct);
    HttpClient client = core.CreateClient();
    try
    {
      await new SolrSchemaInitializer(client).EnsureSchemaAsync(ct);
      return client;
    }
    catch
    {
      client.Dispose();
      throw;
    }
  }

  private static SearchIndexBatch Merge(TestBundle first, TestBundle second) =>
    new([.. first.Batch.Sheets, .. second.Batch.Sheets], [first.Bundle, second.Bundle], [], []);

  // A two-page bundle from one synthetic PDF: the bundle document holds the ACL, the sheets the text.
  private sealed record TestBundle(Bundle Bundle, Sheet First, Sheet Second, SourceFile File, SearchIndexBatch Batch)
  {
    public static TestBundle Create(string[] tokens, string firstText, string secondText, PageTextSource source = PageTextSource.TextLayer)
    {
      // Solr doesn't require unique numbers; random ones keep bundles apart in failure output.
      long number = Random.Shared.NextInt64(1, 10_000_000);
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob", "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, new string('a', SourceFile.ContentHashLength), 2);
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, UploadedAt, "test-uploader");
      bundle.SetAllowedAccessTokens(tokens);
      Sheet first = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First, file.Id, 0, UploadedAt, "test-uploader");
      first.SetPageText(firstText, source);
      Sheet second = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.After(SheetPositions.First), file.Id, 1, UploadedAt, "test-uploader");
      second.SetPageText(secondText, source);
      SearchIndexBatch batch = new([new SheetIndexEntry(first, number, file, []), new SheetIndexEntry(second, number, file, [])], [bundle], [], []);
      return new TestBundle(bundle, first, second, file, batch);
    }
  }
}