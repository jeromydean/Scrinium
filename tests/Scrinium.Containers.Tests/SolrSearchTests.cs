using System.Text.Json;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Containers.Tests;

// SolrSearchService on a real core: the join on root ACLs, the collapse to bundles and highlighting.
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
  public async Task UpdateSheetsAsync_RootAndChild_SearchFindsTheBundleByAChildsText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "First page of Synthetic Document 1", "Second page mentions " + _word);

      await service.UpdateSheetsAsync(bundle.Entries, [], ct);

      SheetSearchResult result = await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);
      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(bundle.Root.Id, hit.RootId);
      Assert.Equal(bundle.Child.Id, hit.SheetId);
      Assert.Equal(bundle.Root.DocumentNumber, hit.DocumentNumber);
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
      await service.UpdateSheetsAsync([.. mine.Entries, .. theirs.Entries], [], ct);
      await SearchUntilAsync(service, _word, [_token, otherToken], r => r.Total == 2, ct);

      SheetSearchResult mineOnly = await service.SearchSheetsAsync(Request(_word), [_token], ct);
      SheetSearchResult none = await service.SearchSheetsAsync(Request(_word), [_token + "-nobody"], ct);

      Assert.Equal(mine.Root.Id, Assert.Single(mineOnly.Hits).RootId);
      Assert.Equal(0, none.Total);
      Assert.Empty(none.Hits);
    }
  }

  [ContainerFact]
  public async Task UpdateSheetsAsync_Delete_RemovesTheSheetFromResults()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SolrSearchService service = new(client);
      TestBundle bundle = TestBundle.Create([_token], "Root page", "Child page with " + _word);
      await service.UpdateSheetsAsync(bundle.Entries, [], ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      await service.UpdateSheetsAsync([], [bundle.Child.Id], ct);

      await SearchUntilAsync(service, _word, [_token], r => r.Total == 0, ct);
      SheetSearchResult rootStillThere = await service.SearchSheetsAsync(Request(string.Empty), [_token], ct);
      Assert.Equal(bundle.Root.Id, Assert.Single(rootStillThere.Hits).SheetId);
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
      await service.UpdateSheetsAsync(bundle.Entries, [], ct);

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
      await service.UpdateSheetsAsync(bundle.Entries, [], ct);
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

  // A two-page bundle: a root holding the ACL and one child, both from one synthetic PDF.
  private sealed record TestBundle(Sheet Root, Sheet Child, IReadOnlyList<SheetIndexEntry> Entries)
  {
    public static TestBundle Create(string[] tokens, string rootText, string childText)
    {
      // Solr doesn't require unique numbers; random ones keep bundles apart in failure output.
      long number = Random.Shared.NextInt64(1, 10_000_000);
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob", "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, new string('a', SourceFile.ContentHashLength), 2);
      Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), number, file.Id, 0, UploadedAt, "test-uploader");
      root.SetAllowedAccessTokens(tokens);
      root.SetPageText(rootText);
      Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, 1, file.Id, 1, UploadedAt, "test-uploader");
      child.SetPageText(childText);
      return new TestBundle(root, child, [new SheetIndexEntry(root, number, file, []), new SheetIndexEntry(child, number, file, [])]);
    }
  }
}