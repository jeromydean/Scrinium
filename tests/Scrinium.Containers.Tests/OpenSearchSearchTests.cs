using System.Text.Json;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Containers.Tests;

// OpenSearchSearchService on a real node. Access is the sheets' own access_tokens (D8), one hit per bundle
// comes from collapse, and the search box text goes through simple_query_string. Cases whose result differs
// from the Solr search used before SEARCH-14 say so; docs/OPENSEARCH_EVALUATION.md lists them. The tests
// share an index; each uses its own token and its own word.
public sealed class OpenSearchSearchTests
{
  private static readonly TimeSpan CommitWait = TimeSpan.FromSeconds(10);
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  // Each is searched as text: no parser switch, no embedded query, no field syntax.
  private static readonly string[] Attempts = ["{!lucene}*:*", "_query_:\"{!lucene}*:*\"", "allowed_access_tokens:*"];

  // Solr found nothing for each (SEARCH-11); simple_query_string ignores the operator and finds the page.
  private static readonly string[] DanglingOperators = ["invoice OR", "AND acme"];

  // Each still finds the "acme invoice" page.
  private static readonly string[] BrokenQueries = ["\"acme invoice", "(acme invoice", "acme invoice)"];

  private readonly OpenSearchFixture _openSearch;
  private readonly string _token = "user_test-" + Guid.NewGuid().ToString("N")[..12];
  private readonly string _word = "synthword" + Guid.NewGuid().ToString("N")[..12];
  private string _index = string.Empty;

  public OpenSearchSearchTests(OpenSearchFixture openSearch)
  {
    _openSearch = openSearch;
  }

  [ContainerFact]
  public async Task UpdateAsync_BundleAndSheets_SearchFindsTheBundleByALaterSheetsText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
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
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      TestBundle bundle = TestBundle.Create([_token], "Scanned letter", "Scanned page reads " + _word, PageTextSource.Ocr);

      await service.UpdateAsync(bundle.Batch, ct);

      SheetSearchResult result = await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);
      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(bundle.Second.Id, hit.SheetId);
      Assert.Contains(hit.Snippet ?? [], part => part.Match && part.Text.Contains(_word, StringComparison.OrdinalIgnoreCase));
      using (JsonDocument doc = await GetSourceAsync(client, bundle.Bundle.Id, OpenSearchDocumentIds.ForSheet(bundle.Bundle.Id, bundle.Second.Id), ct))
      {
        Assert.Equal("ocr", doc.RootElement.GetProperty("_source").GetProperty("text_source").GetString());
      }
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_Tokens_ReturnsOnlyBundlesWhoseAclHasOne()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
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
  public async Task UpdateAsync_AclChangedAndSheetsReindexed_TheBundlesSheetsFollowTheNewTokensTogether()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      string newToken = _token + "-new";
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "Second page about " + _word);
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      // What the indexer sends for a BundleIndexed message after an ACL change: every sheet with the new tokens (SEC-2).
      bundle.Bundle.SetAccess(AccessEntry.ForTokens([newToken], AccessLevel.Manage, AclSource.Person));
      SearchIndexBatch reindex = TestBatches.Of(
        [
          new SheetIndexEntry(bundle.First, bundle.Bundle.DocumentNumber, bundle.File, [], bundle.Bundle.AllowedAccessTokens),
          new SheetIndexEntry(bundle.Second, bundle.Bundle.DocumentNumber, bundle.File, [], bundle.Bundle.AllowedAccessTokens),
        ]);
      await service.UpdateAsync(reindex, ct);

      await SearchUntilAsync(service, _word, [newToken], r => r.Total == 1, ct);
      SheetSearchResult oldToken = await service.SearchSheetsAsync(Request(_word), [_token], ct);
      Assert.Equal(0, oldToken.Total);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_Sheet_StoresItsBundlesTokensInAccessTokensOnly()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "More");
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      using (JsonDocument doc = await GetSourceAsync(client, bundle.Bundle.Id, OpenSearchDocumentIds.ForSheet(bundle.Bundle.Id, bundle.First.Id), ct))
      {
        JsonElement sheet = doc.RootElement.GetProperty("_source");
        Assert.Equal(_token, Assert.Single(sheet.GetProperty("access_tokens").EnumerateArray()).GetString());
        Assert.False(sheet.TryGetProperty("allowed_access_tokens", out _));
      }
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_SeveralSheetsOfABundleMatchEqually_ReturnsTheBundleOnceByItsFirstSheet()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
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
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      TestBundle bundle = TestBundle.Create([_token], "First page", "Second page with " + _word);
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      await service.UpdateAsync(new SearchIndexBatch([], [new SheetDocumentKey(bundle.Bundle.Id, bundle.Second.Id)], []) { Bundles = BundleIndexEntry.FromSheets([bundle.Batch.Sheets[0]]) }, ct);

      await SearchUntilAsync(service, _word, [_token], r => r.Total == 0, ct);
      SheetSearchResult firstStillThere = await service.SearchSheetsAsync(Request(string.Empty), [_token], ct);
      Assert.Equal(bundle.First.Id, Assert.Single(firstStillThere.Hits).SheetId);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_BundleDelete_RemovesAllItsSheetsAndNoOtherBundles()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle deleted = Page("Page about " + _word);
      TestBundle kept = Page("Other page about " + _word);
      OpenSearchSearchService service = await IndexAsync(client, ct, deleted, kept);

      // A bundle that no longer exists (RET-1's purge, a merge's emptied source): its sheets leave with it,
      // right away, even without a delete per sheet. The update refreshes before deleting, so sheets written
      // a moment ago go too.
      await service.UpdateAsync(new SearchIndexBatch([], [], [deleted.Bundle.Id]), ct);

      SheetSearchResult result = await service.SearchSheetsAsync(Request(_word), [_token], ct);
      Assert.Equal(kept.Bundle.Id, Assert.Single(result.Hits).BundleId);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_BundleDeleteRightAfterItsSheetsWereWritten_RemovesThem()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      TestBundle bundle = Page("Page about " + _word);

      // No wait between the two: the sheets are not searchable yet when the delete starts.
      await service.UpdateAsync(bundle.Batch, ct);
      await service.UpdateAsync(new SearchIndexBatch([], [], [bundle.Bundle.Id]), ct);

      await RefreshAsync(client, ct);
      SheetSearchResult result = await service.SearchSheetsAsync(Request(_word), [_token], ct);
      Assert.Equal(0, result.Total);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_SheetMovedToAnotherBundle_IsFoundOnceUnderItsNewBundle()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      TestBundle source = TestBundle.Create([_token], "First page", "Second page with " + _word);
      TestBundle target = TestBundle.Create([_token], "Other first page", "Other second page");
      await service.UpdateAsync(Merge(source, target), ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1 && r.Hits[0].BundleId == source.Bundle.Id, ct);

      // What the consumer sends for a move: the sheet under its new bundle, and its old document deleted.
      Identity oldBundleId = source.Second.BundleId;
      source.Second.MoveTo(target.Bundle.Id, target.Second.Position + SheetPositions.Step);
      SheetIndexEntry moved = new(source.Second, target.Bundle.DocumentNumber, source.File, [], target.Bundle.AllowedAccessTokens);
      SearchIndexBatch move = new([moved], [new SheetDocumentKey(oldBundleId, source.Second.Id)], [])
      {
        Bundles = BundleIndexEntry.FromSheets([source.Batch.Sheets[0], .. target.Batch.Sheets, moved]),
      };
      await service.UpdateAsync(move, ct);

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
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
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
  public async Task SearchSheetsAsync_EachSort_OrdersTheBundlesAndPagesInThatOrder()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle oldest = TestBundle.Create([_token], "sorted ledger", "filler", documentNumber: 20, uploadedAt: UploadedAt);
      TestBundle newest = TestBundle.Create([_token], "sorted ledger", "filler", documentNumber: 30, uploadedAt: UploadedAt.AddDays(2));
      TestBundle middle = TestBundle.Create([_token], "sorted ledger", "filler", documentNumber: 10, uploadedAt: UploadedAt.AddDays(1));
      OpenSearchSearchService service = await IndexAsync(client, ct, oldest, newest, middle);

      async Task<List<Identity>> OrderAsync(string query, SearchSort sort, int offset = 0, int limit = 20) =>
        (await service.SearchSheetsAsync(new SheetSearchRequest(query, offset, limit, SheetSearchFilters.None, sort), [_token], ct)).Hits.Select(h => h.BundleId).ToList();

      Assert.Equal([newest.Bundle.Id, middle.Bundle.Id, oldest.Bundle.Id], await OrderAsync("ledger", SearchSort.UploadedNewest));
      Assert.Equal([oldest.Bundle.Id, middle.Bundle.Id, newest.Bundle.Id], await OrderAsync("ledger", SearchSort.UploadedOldest));
      Assert.Equal([middle.Bundle.Id, oldest.Bundle.Id, newest.Bundle.Id], await OrderAsync("ledger", SearchSort.DocumentNumberAscending));
      Assert.Equal([newest.Bundle.Id, oldest.Bundle.Id, middle.Bundle.Id], await OrderAsync("ledger", SearchSort.DocumentNumberDescending));
      Assert.Equal([newest.Bundle.Id, middle.Bundle.Id, oldest.Bundle.Id], await OrderAsync(string.Empty, SearchSort.Relevance));
      Assert.Equal([middle.Bundle.Id, newest.Bundle.Id], await OrderAsync("ledger", SearchSort.UploadedOldest, offset: 1, limit: 2));
      SheetSearchResult sorted = await service.SearchSheetsAsync(new SheetSearchRequest("ledger", 0, 20, SheetSearchFilters.None, SearchSort.DocumentNumberAscending), [_token], ct);
      Assert.Equal(3, sorted.Total);
      Assert.All(sorted.Hits, h => Assert.Equal(SheetPositions.First, h.Position));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_FileWithTitleAndAuthor_ReturnsThemOnTheHit()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle titled = TestBundle.Create(
        [_token], "titled covenant", "filler",
        metadata: [new MetadataEntry(FileMetadataKeys.Title, "Lease agreement"), new MetadataEntry(FileMetadataKeys.Author, "Alex Morgan")]);
      TestBundle plain = Page("plain covenant");
      OpenSearchSearchService service = await IndexAsync(client, ct, titled, plain);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("covenant"), [_token], ct);

      SheetSearchHit titledHit = result.Hits.Single(h => h.BundleId == titled.Bundle.Id);
      Assert.Equal(("Lease agreement", "Alex Morgan"), (titledHit.FileTitle, titledHit.FileAuthor));
      SheetSearchHit plainHit = result.Hits.Single(h => h.BundleId == plain.Bundle.Id);
      Assert.Equal((null, null), (plainHit.FileTitle, plainHit.FileAuthor));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_WordInTheTitle_FindsTheDocumentAboveOneWithTheWordInItsPageText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      Identity type = Identity.FromGuid(Guid.NewGuid());
      Identity tag = Identity.FromGuid(Guid.NewGuid());
      TestBundle inText = Page("the " + _word + " appears on this page among other words");
      TestBundle titled = Page("nothing relevant here");
      TestBundle withProperties = titled with
      {
        Batch = TestBatches.Of(titled.Batch.Sheets.Select(e => e with { Title = "Signed " + _word, DocumentTypeId = type, TagIds = [tag] })),
      };
      OpenSearchSearchService service = await IndexAsync(client, ct, inText, withProperties);

      SheetSearchResult result = await service.SearchSheetsAsync(Request(_word), [_token], ct);

      Assert.Equal([titled.Bundle.Id, inText.Bundle.Id], result.Hits.Select(h => h.BundleId));
      SheetSearchHit hit = result.Hits[0];
      Assert.Equal(("Signed " + _word, (Identity?)type), (hit.Title, hit.DocumentTypeId));
      Assert.Equal([tag], hit.TagIds ?? []);
      Assert.Null(result.Hits[1].Title);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_TypeAndTagFilters_OrWithinAFilterAndAcrossFiltersAnd()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      Identity contract = Identity.FromGuid(Guid.NewGuid());
      Identity invoice = Identity.FromGuid(Guid.NewGuid());
      Identity finance = Identity.FromGuid(Guid.NewGuid());
      Identity legal = Identity.FromGuid(Guid.NewGuid());
      TestBundle contractFinance = WithProperties(Page(_word + " one"), contract, [finance]);
      TestBundle invoiceLegal = WithProperties(Page(_word + " two"), invoice, [legal]);
      TestBundle untypedFinance = WithProperties(Page(_word + " three"), null, [finance]);
      TestBundle untypedBare = Page(_word + " four");
      OpenSearchSearchService service = await IndexAsync(client, ct, contractFinance, invoiceLegal, untypedFinance, untypedBare);

      SheetSearchResult eitherType = await service.SearchSheetsAsync(Filtered(new() { DocumentTypeIds = [contract.Value, invoice.Value] }), [_token], ct);
      SheetSearchResult untyped = await service.SearchSheetsAsync(Filtered(new() { IncludeUntyped = true }), [_token], ct);
      SheetSearchResult contractOrUntyped = await service.SearchSheetsAsync(Filtered(new() { DocumentTypeIds = [contract.Value], IncludeUntyped = true }), [_token], ct);
      SheetSearchResult eitherTag = await service.SearchSheetsAsync(Filtered(new() { TagIds = [finance.Value, legal.Value] }), [_token], ct);
      SheetSearchResult untypedAndFinance = await service.SearchSheetsAsync(Filtered(new() { IncludeUntyped = true, TagIds = [finance.Value] }), [_token], ct);

      Assert.Equal(Ids(contractFinance, invoiceLegal), Sorted(eitherType));
      Assert.Equal(Ids(untypedFinance, untypedBare), Sorted(untyped));
      Assert.Equal(Ids(contractFinance, untypedFinance, untypedBare), Sorted(contractOrUntyped));
      Assert.Equal(Ids(contractFinance, invoiceLegal, untypedFinance), Sorted(eitherTag));
      Assert.Equal(Ids(untypedFinance), Sorted(untypedAndFinance));
    }

    SheetSearchRequest Filtered(SheetSearchFilters filters) => new(_word, 0, 20, filters);
  }

  private static TestBundle WithProperties(TestBundle bundle, Identity? type, Identity[] tags) => bundle with
  {
    Batch = TestBatches.Of(bundle.Batch.Sheets.Select(e => e with { DocumentTypeId = type, TagIds = tags })),
  };

  private static List<Identity> Ids(params TestBundle[] bundles) => bundles.Select(b => b.Bundle.Id).OrderBy(i => i.Value).ToList();

  private static List<Identity> Sorted(SheetSearchResult result) => result.Hits.Select(h => h.BundleId).OrderBy(i => i.Value).ToList();

  [ContainerFact]
  public async Task SearchSheetsAsync_Or_FindsDocumentsWithEitherWord()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle invoice = Page("acme invoice");
      TestBundle receipt = Page("acme receipt");
      TestBundle memo = Page("acme memo");
      OpenSearchSearchService service = await IndexAsync(client, ct, invoice, receipt, memo);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("invoice OR receipt"), [_token], ct);

      AssertBundles(result, invoice, receipt);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_TwoWords_FindsOnlyDocumentsWithBoth()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle both = Page("invoice with receipt");
      TestBundle one = Page("invoice alone");
      OpenSearchSearchService service = await IndexAsync(client, ct, both, one);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("invoice receipt"), [_token], ct);

      AssertBundles(result, both);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_ExcludedWord_HidesDocumentsWithItInPageTextOrFileName()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle clean = Page("acme report");
      TestBundle draftText = Page("acme report draft");
      TestBundle draftName = Page("acme report", "report-draft.pdf");
      OpenSearchSearchService service = await IndexAsync(client, ct, clean, draftText, draftName);

      SheetSearchResult minus = await service.SearchSheetsAsync(Request("acme -draft"), [_token], ct);
      SheetSearchResult not = await service.SearchSheetsAsync(Request("acme NOT draft"), [_token], ct);

      AssertBundles(minus, clean);
      AssertBundles(not, clean);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_Phrase_MatchesTheWordsInOrderOnly()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle inOrder = Page("payment due date is near");
      TestBundle reversed = Page("payment date due is near");
      OpenSearchSearchService service = await IndexAsync(client, ct, inOrder, reversed);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("\"due date\""), [_token], ct);

      AssertBundles(result, inOrder);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_Prefix_FindsWordsStartingWithIt()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle invoices = Page("several invoices attached");
      TestBundle other = Page("several letters attached");
      OpenSearchSearchService service = await IndexAsync(client, ct, invoices, other);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("inv*"), [_token], ct);

      AssertBundles(result, invoices);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_ParenthesesAroundOr_RequireTheWordOutside()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle invoice = Page("acme invoice");
      TestBundle receipt = Page("acme receipt");
      TestBundle memo = Page("acme memo");
      TestBundle noAcme = Page("invoice elsewhere");
      OpenSearchSearchService service = await IndexAsync(client, ct, invoice, receipt, memo, noAcme);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("acme (invoice OR receipt)"), [_token], ct);

      AssertBundles(result, invoice, receipt);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_OrWithoutParentheses_JoinsTheWordsBeforeItWithTheWordAfter()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle invoice = Page("acme invoice");
      TestBundle receipt = Page("acme receipt");
      TestBundle memo = Page("acme memo");
      TestBundle noAcme = Page("invoice elsewhere");
      OpenSearchSearchService service = await IndexAsync(client, ct, invoice, receipt, memo, noAcme);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("acme invoice OR receipt"), [_token], ct);

      // Differs from the old Solr search ({invoice, receipt, memo}): simple_query_string reads left to right, so this is
      // (acme invoice) OR receipt. "acme memo" has neither side; "invoice elsewhere" lacks acme.
      AssertBundles(result, invoice, receipt);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_WordsInDifferentFields_FindTheDocument()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle split = Page("invoice details", "acme-letter.pdf");
      TestBundle other = Page("invoice details");
      OpenSearchSearchService service = await IndexAsync(client, ct, split, other);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("acme invoice"), [_token], ct);

      AssertBundles(result, split);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_CommonEnglishWordInTheQuery_StillFindsThePageText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle page = Page("the invoice is attached");
      OpenSearchSearchService service = await IndexAsync(client, ct, page);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("the invoice"), [_token], ct);

      AssertBundles(result, page);
    }
  }

  // ING-8: a barcode is found by its whole value or its beginning, not by a part of it.
  [ContainerFact]
  public async Task SearchSheetsAsync_BarcodeValue_FindsThePageByTheWholeValueOrItsBeginning()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle page = Page("a page with codes on it");
      page.Second.SetBarcodes(
      [
        Barcode(page.Second, 0, "INV-2736-0042"),
        Barcode(page.Second, 1, "Lot|77 A"),
        Barcode(page.Second, 2, "https://example.com/documents/42"),
      ]);
      TestBundle other = Page("a page without codes");
      OpenSearchSearchService service = await IndexAsync(client, ct, page, other);

      foreach (string found in new[] { "INV-2736-0042", "inv-2736-0042", "INV-2736*", "\"Lot|77 A\"", "\"lot|77 a\"", "https://example.com/documents/42", "https://example.com*", "filler INV-2736-0042" })
      {
        SheetSearchResult result = await service.SearchSheetsAsync(Request(found), [_token], ct);
        Assert.Equal([(found, page.Second.Id)], result.Hits.Select(h => (found, h.SheetId)));
      }

      foreach (string missed in new[] { "2736", "0042", "2736-0042", "documents", "example.com" })
      {
        Assert.Equal((missed, 0), (missed, (await service.SearchSheetsAsync(Request(missed), [_token], ct)).Hits.Count));
      }

      Assert.Empty((await service.SearchSheetsAsync(Request("INV-2736-0042"), [_token + "-nobody"], ct)).Hits);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_WordWithoutAccents_FindsTheAccentedPageTextAndMarksItInTheSnippet()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle accented = Page("Patient Zoë Brönnimann-Lefèvre was seen today");
      TestBundle other = Page("Patient Alex Morgan was seen today");
      OpenSearchSearchService service = await IndexAsync(client, ct, accented, other);

      SheetSearchResult zoe = await service.SearchSheetsAsync(Request("zoe"), [_token], ct);
      SheetSearchResult bronnimann = await service.SearchSheetsAsync(Request("bronnimann"), [_token], ct);
      SheetSearchResult lefevre = await service.SearchSheetsAsync(Request("LEFEVRE"), [_token], ct);

      AssertBundles(zoe, accented);
      AssertBundles(bronnimann, accented);
      AssertBundles(lefevre, accented);
      IReadOnlyList<SearchSnippetPart>? snippet = Assert.Single(zoe.Hits).Snippet;
      Assert.NotNull(snippet);
      Assert.Contains(new SearchSnippetPart("Zoë", true), snippet);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_AccentedWord_FindsBothSpellingsAndRanksTheExactOneFirst()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle plain = Page("Patient Zoe Bronnimann was seen today");
      TestBundle accented = Page("Patient Zoë Brönnimann was seen today");
      OpenSearchSearchService service = await IndexAsync(client, ct, plain, accented);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("Brönnimann"), [_token], ct);

      Assert.Equal([accented.Bundle.Id, plain.Bundle.Id], result.Hits.Select(h => h.BundleId).ToList());
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_LowercaseOr_IsAnIgnoredStopWordNotAnOperator()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle withOr = Page("photo", "black-or-white.pdf");
      TestBundle withAnd = Page("photo", "black-and-white.pdf");
      TestBundle blackOnly = Page("photo", "black-cat.pdf");
      OpenSearchSearchService service = await IndexAsync(client, ct, withOr, withAnd, blackOnly);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("black or white"), [_token], ct);

      // Differs from the old Solr search (only black-or-white.pdf): every English stop word, "or" included, is dropped from
      // query text in every field (OpenSearchMapping), so this is "black white". It is still no operator.
      AssertBundles(result, withOr, withAnd);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_ParserSwitchOrEmbeddedQuery_IsSearchedAsTextAndCannotWidenAccess()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      string otherToken = _token + "-other";
      TestBundle mine = Page("acme invoice");
      TestBundle theirs = TestBundle.Create([otherToken], "acme invoice", "filler");
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      await service.UpdateAsync(Merge(mine, theirs), ct);
      await SearchUntilAsync(service, string.Empty, [_token, otherToken], r => r.Total == 2, ct);

      foreach (string attempt in Attempts)
      {
        SheetSearchResult result = await service.SearchSheetsAsync(Request(attempt), [_token], ct);

        Assert.True(result.Total == 0, "'" + attempt + "' found " + result.Total + " bundles; it should be searched as text.");
      }
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_BrokenSyntax_IsSearchedAsText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle page = Page("acme invoice");
      OpenSearchSearchService service = await IndexAsync(client, ct, page);

      List<string> totals = [];
      foreach (string broken in BrokenQueries)
      {
        SheetSearchResult result = await service.SearchSheetsAsync(Request(broken), [_token], ct);
        totals.Add(broken + " => " + result.Total);
      }

      Assert.Equal(BrokenQueries.Select(q => q + " => 1"), totals);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_MatchAllSyntax_IsSearchedAsTextAndFindsNothing()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      string otherToken = _token + "-other";
      TestBundle mine = Page("acme invoice");
      TestBundle theirs = TestBundle.Create([otherToken], "acme invoice", "filler");
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      await service.UpdateAsync(Merge(mine, theirs), ct);
      await SearchUntilAsync(service, string.Empty, [_token, otherToken], r => r.Total == 2, ct);

      // Differs from the old Solr search, where edismax matches everything for *:*: simple_query_string has no match-all
      // syntax, so it searches for the text and finds nothing. The access filter applies either way.
      SheetSearchResult result = await service.SearchSheetsAsync(Request("*:*"), [_token], ct);

      AssertBundles(result);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_DanglingOperator_IsIgnored()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle page = Page("acme invoice");
      OpenSearchSearchService service = await IndexAsync(client, ct, page);

      // Differs from the old Solr search (nothing found): an operator with nothing on one side is ignored.
      List<string> totals = [];
      foreach (string dangling in DanglingOperators)
      {
        SheetSearchResult result = await service.SearchSheetsAsync(Request(dangling), [_token], ct);
        totals.Add(dangling + " => " + result.Total);
      }

      Assert.Equal(DanglingOperators.Select(q => q + " => 1"), totals);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_Or_MarksTheMatchingWordInTheSnippet()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle page = Page("the signed receipt is here");
      OpenSearchSearchService service = await IndexAsync(client, ct, page);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("invoice OR receipt"), [_token], ct);

      IReadOnlyList<SearchSnippetPart>? snippet = Assert.Single(result.Hits).Snippet;
      Assert.NotNull(snippet);
      Assert.Contains(new SearchSnippetPart("receipt", true), snippet);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_WholeNumber_FindsTheBundleByItsDocumentNumber()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle page = Page("acme invoice");
      TestBundle other = Page("acme invoice");
      OpenSearchSearchService service = await IndexAsync(client, ct, page, other);

      SheetSearchResult result = await service.SearchSheetsAsync(
        Request(page.Bundle.DocumentNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)), [_token], ct);

      AssertBundles(result, page);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_SingularWord_FindsThePluralThroughEnglishStemming()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle plural = Page("the attached invoices were paid");
      TestBundle other = Page("the attached letters were sent");
      OpenSearchSearchService service = await IndexAsync(client, ct, plural, other);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("invoice attaching"), [_token], ct);

      AssertBundles(result, plural);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_StopWordInAFileName_StillMatchesTheOtherWords()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle named = Page("filler text", "the-acme-letter.pdf");
      OpenSearchSearchService service = await IndexAsync(client, ct, named);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("the acme letter"), [_token], ct);

      AssertBundles(result, named);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_Filters_KeepOnlyBundlesMatchingEveryFilter()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      TestBundle match = Page("acme invoice", "Acme_Invoice-2026.pdf");
      TestBundle otherName = Page("acme invoice", "letter.pdf");
      OpenSearchSearchService service = await IndexAsync(client, ct, match, otherName);
      DateOnly day = DateOnly.FromDateTime(UploadedAt.UtcDateTime);
      SheetSearchFilters filters = new()
      {
        DocumentNumbers = [match.Bundle.DocumentNumber, otherName.Bundle.DocumentNumber],
        ContentTypes = [ContentTypes.Pdf],
        FileName = "invoice acme",
        UploadedFrom = day,
        UploadedTo = day,
        UploadedBy = [TestPrincipals.Alice.Value.ToString()],
      };

      SheetSearchResult matching = await service.SearchSheetsAsync(new SheetSearchRequest("acme", 0, 20, filters), [_token], ct);
      SheetSearchResult dayBefore = await service.SearchSheetsAsync(
        new SheetSearchRequest("acme", 0, 20, filters with { UploadedFrom = day.AddDays(-1), UploadedTo = day.AddDays(-1) }), [_token], ct);
      SheetSearchResult otherType = await service.SearchSheetsAsync(
        new SheetSearchRequest("acme", 0, 20, filters with { ContentTypes = ["text/plain"] }), [_token], ct);

      AssertBundles(matching, match);
      AssertBundles(dayBefore);
      AssertBundles(otherType);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_MatchesOnPages2And5Of6_ReturnsThoseSheetsInPositionOrderAndCount2()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      LongBundle bundle = LongBundle.Create([_token], PagesWith(6, _word, 2, 5));
      OpenSearchSearchService service = await IndexLongAsync(client, bundle, ct);

      SheetSearchResult result = await service.SearchSheetsAsync(Request(_word, matchingPages: 20), [_token], ct);

      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(
        [new MatchingSheet(bundle.Sheets[1].Id, bundle.Sheets[1].Position), new MatchingSheet(bundle.Sheets[4].Id, bundle.Sheets[4].Position)],
        hit.MatchingSheets);
      Assert.Equal(2, hit.MatchingSheetCount);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_MoreMatchingPagesThanTheCap_ListsTheFirstByPositionAndCountsThemAll()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      LongBundle bundle = LongBundle.Create([_token], PagesWith(6, _word, 1, 3, 4, 6));
      OpenSearchSearchService service = await IndexLongAsync(client, bundle, ct);

      SheetSearchResult result = await service.SearchSheetsAsync(Request(_word, matchingPages: 2), [_token], ct);

      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal([bundle.Sheets[0].Id, bundle.Sheets[2].Id], hit.MatchingSheets?.Select(m => m.SheetId));
      Assert.Equal(4, hit.MatchingSheetCount);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_ThousandMatchingPages_IsAllowedByTheIndex()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      LongBundle bundle = LongBundle.Create([_token], PagesWith(3, _word, 1, 2, 3));
      OpenSearchSearchService service = await IndexLongAsync(client, bundle, ct);

      SheetSearchResult result = await service.SearchSheetsAsync(Request(_word, matchingPages: OpenSearchMapping.MaxInnerResultWindow), [_token], ct);

      Assert.Equal(3, Assert.Single(result.Hits).MatchingSheets?.Count);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_SeveralBundles_CountsEachBundlesMatchingSheetsAndTookIsRead()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      LongBundle three = LongBundle.Create([_token], PagesWith(6, _word, 1, 2, 6));
      LongBundle two = LongBundle.Create([_token], PagesWith(4, _word, 3, 4));
      OpenSearchSearchService service = await IndexLongAsync(client, three, ct, two);

      SheetSearchResult result = await service.SearchSheetsAsync(Request(_word, matchingPages: 20), [_token], ct);

      Assert.Equal(2, result.Total);
      Assert.True(result.TookMs >= 0);
      Assert.Equal(
        [(three.Bundle.Id, 3L), (two.Bundle.Id, 2L)],
        result.Hits.Select(h => (h.BundleId, h.MatchingSheetCount ?? -1)).OrderByDescending(h => h.Item2));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_SheetsIndexedWithOtherTokens_AreLeftOutOfMatchingPagesCountsAndSnippets()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      // Sheets out of step with their entry (never written like this by the indexer): the entry has the first page's token,
      // pages 3 and 4 another. Each request checks the documents it reads, so nobody gets more than either allows.
      string otherToken = _token + "-other";
      LongBundle bundle = LongBundle.Create([_token], PagesWith(4, _word, 1, 2, 3, 4), sheetIndex => sheetIndex >= 2 ? [otherToken] : [_token]);
      OpenSearchSearchService service = await IndexLongAsync(client, bundle, ct);

      SheetSearchResult mine = await service.SearchSheetsAsync(Request(_word, matchingPages: 20), [_token], ct);
      SheetSearchResult theirs = await service.SearchSheetsAsync(Request(_word, matchingPages: 20), [otherToken], ct);

      SheetSearchHit hit = Assert.Single(mine.Hits);
      Assert.Equal([bundle.Sheets[0].Id, bundle.Sheets[1].Id], hit.MatchingSheets?.Select(m => m.SheetId));
      Assert.Equal(2, hit.MatchingSheetCount);
      Assert.Equal(bundle.Sheets[0].Id, hit.SheetId);
      Assert.Equal(0, theirs.Total);
      Assert.Empty(theirs.Hits);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_BlankQuery_CountsTheBundlesSheetsWithoutListingThem()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      LongBundle bundle = LongBundle.Create([_token], PagesWith(5, _word));
      OpenSearchSearchService service = await IndexLongAsync(client, bundle, ct);

      SheetSearchResult result = await service.SearchSheetsAsync(Request(string.Empty, matchingPages: 20), [_token], ct);

      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Null(hit.MatchingSheets);
      Assert.Equal(5, hit.MatchingSheetCount);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_NoMatchingPagesAsked_ReturnsNeitherSheetsNorCount()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      LongBundle bundle = LongBundle.Create([_token], PagesWith(3, _word, 2));
      OpenSearchSearchService service = await IndexLongAsync(client, bundle, ct);

      SheetSearchResult result = await service.SearchSheetsAsync(Request(_word, matchingPages: 0), [_token], ct);

      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Null(hit.MatchingSheets);
      Assert.Null(hit.MatchingSheetCount);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_WordsOnDifferentPages_FindTheBundleButNotAsAPhraseOrWithinOnePage()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      LongBundle bundle = LongBundle.Create([_token], ["cover sheet", "the lease mentions acme", "warranty terms follow", "blank filler"]);
      OpenSearchSearchService service = await IndexLongAsync(client, bundle, ct);

      SheetSearchResult apart = await service.SearchSheetsAsync(Request("acme warranty", matchingPages: 20), [_token], ct);
      SheetSearchResult phrase = await service.SearchSheetsAsync(Request("\"acme warranty\""), [_token], ct);
      SheetSearchResult onePage = await service.SearchSheetsAsync(Request("acme warranty") with { WithinOnePage = true }, [_token], ct);
      SheetSearchResult missing = await service.SearchSheetsAsync(Request("acme warranty absentword"), [_token], ct);

      SheetSearchHit hit = Assert.Single(apart.Hits);
      Assert.Equal((1L, bundle.Bundle.Id, 2L), (apart.Total, hit.BundleId, hit.MatchingSheetCount ?? -1));
      Assert.Equal([bundle.Sheets[1].Id, bundle.Sheets[2].Id], hit.MatchingSheets?.Select(m => m.SheetId));
      Assert.Contains(hit.SheetId, hit.MatchingSheets?.Select(m => m.SheetId) ?? []);
      Assert.Contains(hit.Snippet ?? [], p => p.Match);
      // The words end one page and start the next: a phrase never crosses the page break.
      Assert.Equal((0L, 0L, 0L), (phrase.Total, onePage.Total, missing.Total));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_BothWordsOnOnePage_RanksAboveWordsOnDifferentPages()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      // The first bundle repeats both words, so text score alone would put it first.
      LongBundle apart = LongBundle.Create([_token], ["acme acme acme", "warranty warranty warranty"]);
      LongBundle together = LongBundle.Create([_token], ["acme " + string.Join(' ', Enumerable.Repeat("filler", 300)) + " warranty", "another filler page"]);
      OpenSearchSearchService service = await IndexLongAsync(client, apart, ct, together);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("warranty acme"), [_token], ct);

      Assert.Equal([together.Bundle.Id, apart.Bundle.Id], result.Hits.Select(h => h.BundleId));
      Assert.Equal(together.Sheets[0].Id, result.Hits[0].SheetId);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_ExcludedWord_LeavesOutABundleWithItOnAnyPageAndAddsNoPages()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      LongBundle clean = LongBundle.Create([_token], ["acme report", "filler", "filler again"]);
      LongBundle draftLater = LongBundle.Create([_token], ["acme report", "filler", "this is a draft"]);
      OpenSearchSearchService service = await IndexLongAsync(client, clean, ct, draftLater);

      SheetSearchResult result = await service.SearchSheetsAsync(Request("acme -draft", matchingPages: 20), [_token], ct);
      SheetSearchResult onlyExcluded = await service.SearchSheetsAsync(Request("-draft", matchingPages: 20), [_token], ct);

      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(clean.Bundle.Id, hit.BundleId);
      Assert.Equal([clean.Sheets[0].Id], hit.MatchingSheets?.Select(m => m.SheetId));
      Assert.Equal(1, hit.MatchingSheetCount);
      Assert.Equal(clean.Bundle.Id, Assert.Single(onlyExcluded.Hits).BundleId);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_UnreadableBundle_NeverAppearsCountsOrGivesASnippet()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      string otherToken = _token + "-other";
      LongBundle mine = LongBundle.Create([_token], ["acme page", "warranty page"]);
      LongBundle theirs = LongBundle.Create([otherToken], ["acme secretword", "warranty secretword"]);
      OpenSearchSearchService service = await IndexLongAsync(client, mine, ct, theirs);

      foreach (string query in new[] { "acme warranty", "acme", string.Empty })
      {
        SheetSearchResult result = await service.SearchSheetsAsync(Request(query, matchingPages: 20), [_token], ct);
        Assert.Equal((query, 1L), (query, result.Total));
        SheetSearchHit hit = Assert.Single(result.Hits);
        Assert.Equal(mine.Bundle.Id, hit.BundleId);
        Assert.DoesNotContain(hit.Snippet ?? [], p => p.Text.Contains("secretword", StringComparison.Ordinal));
      }

      Assert.Equal(0, (await service.SearchSheetsAsync(Request("secretword"), [_token], ct)).Total);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_PagingThroughEqualBundles_NeitherRepeatsNorSkipsOne()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      // Seven bundles that tie on score, upload time, page count and type.
      LongBundle[] bundles = [.. Enumerable.Range(0, 7).Select(_ => LongBundle.Create([_token], ["acme page", "warranty page"]))];
      OpenSearchSearchService service = await IndexLongAsync(client, bundles[0], ct, bundles[1..]);
      List<Guid> expected = [.. bundles.Select(b => b.Bundle.Id.Value).Order()];

      foreach (SearchSort sort in Enum.GetValues<SearchSort>())
      {
        List<Guid> seen = [];
        for (int offset = 0; offset < 8; offset += 2)
        {
          SheetSearchResult page = await service.SearchSheetsAsync(new SheetSearchRequest("acme warranty", offset, 2, SheetSearchFilters.None, sort), [_token], ct);
          Assert.Equal((sort, 7L), (sort, page.Total));
          seen.AddRange(page.Hits.Select(h => h.BundleId.Value));
        }

        Assert.Equal(expected, seen.Order());
      }
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_FiltersMetByDifferentFiles_FindTheBundle()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SheetIndexEntry scan = SortEntry(contentType: ContentTypes.Tiff, fileName: "scan.tif");
      SheetIndexEntry letter = SortEntry(fileName: "letter.pdf", bundleId: scan.Sheet.BundleId, position: SheetPositions.After(SheetPositions.First));
      SheetIndexEntry other = SortEntry(fileName: "letter.pdf");
      OpenSearchSearchService service = await IndexEntriesAsync(client, ct, scan, letter, other);
      SheetSearchFilters filters = new() { ContentTypes = [ContentTypes.Tiff], FileName = "letter" };

      SheetSearchResult result = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, filters), [_token], ct);

      Assert.Equal(scan.Sheet.BundleId, Assert.Single(result.Hits).BundleId);
    }
  }

  // Page texts for a bundle of pageCount pages; the given 1-based pages mention the word.
  private static string[] PagesWith(int pageCount, string word, params int[] matchingPages) =>
    Enumerable.Range(1, pageCount)
      .Select(page => matchingPages.Contains(page) ? "Synthetic page " + page + " mentions " + word : "Synthetic filler page " + page)
      .ToArray();

  // Indexes the bundles and waits until a search for this test's word sees all of them.
  private async Task<OpenSearchSearchService> IndexLongAsync(HttpClient client, LongBundle first, CancellationToken ct, params LongBundle[] more)
  {
    OpenSearchSearchService service = TestSearchService.Create(client, _index);
    LongBundle[] bundles = [first, .. more];
    await service.UpdateAsync(TestBatches.Of(bundles.SelectMany(b => b.Entries)), ct);
    await RefreshAsync(client, ct);
    return service;
  }

  // Makes every write so far searchable now, instead of waiting for the next refresh.
  private async Task RefreshAsync(HttpClient client, CancellationToken ct)
  {
    using (HttpResponseMessage response = await client.PostAsync(Uri.EscapeDataString(_index) + "/_refresh", null, ct))
    {
      response.EnsureSuccessStatusCode();
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_TitleSort_IgnoresCaseAndAccentsInBothDirections()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SheetIndexEntry apple = SortEntry(title: "apple");
      SheetIndexEntry angstrom = SortEntry(title: "Ångström");
      SheetIndexEntry banana = SortEntry(title: "Banana");
      OpenSearchSearchService service = await IndexEntriesAsync(client, ct, apple, angstrom, banana);

      Assert.Equal([angstrom.Sheet.BundleId, apple.Sheet.BundleId, banana.Sheet.BundleId], await SortedAsync(service, SearchSort.TitleAscending, ct));
      Assert.Equal([banana.Sheet.BundleId, apple.Sheet.BundleId, angstrom.Sheet.BundleId], await SortedAsync(service, SearchSort.TitleDescending, ct));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_AuthorSort_PutsABlankAuthorLastInBothDirections()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SheetIndexEntry zed = SortEntry(author: "zed");
      SheetIndexEntry none = SortEntry();
      SheetIndexEntry abe = SortEntry(author: "Abe");
      OpenSearchSearchService service = await IndexEntriesAsync(client, ct, zed, none, abe);

      Assert.Equal([abe.Sheet.BundleId, zed.Sheet.BundleId, none.Sheet.BundleId], await SortedAsync(service, SearchSort.AuthorAscending, ct));
      Assert.Equal([zed.Sheet.BundleId, abe.Sheet.BundleId, none.Sheet.BundleId], await SortedAsync(service, SearchSort.AuthorDescending, ct));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_PagesSort_OrdersByThePageCountInBothDirections()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SheetIndexEntry one = SortEntry(pageCount: 1);
      SheetIndexEntry twelve = SortEntry(pageCount: 12);
      SheetIndexEntry three = SortEntry(pageCount: 3);
      OpenSearchSearchService service = await IndexEntriesAsync(client, ct, one, twelve, three);

      Assert.Equal([one.Sheet.BundleId, three.Sheet.BundleId, twelve.Sheet.BundleId], await SortedAsync(service, SearchSort.PagesAscending, ct));
      Assert.Equal([twelve.Sheet.BundleId, three.Sheet.BundleId, one.Sheet.BundleId], await SortedAsync(service, SearchSort.PagesDescending, ct));
      SheetSearchResult result = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, SheetSearchFilters.None, SearchSort.PagesAscending), [_token], ct);
      Assert.Equal([1, 3, 12], result.Hits.Select(h => h.PageCount));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_FileTypeSort_OrdersByTheLabelWithUnknownTypesLast()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SheetIndexEntry tiff = SortEntry(contentType: ContentTypes.Tiff);
      SheetIndexEntry unknown = SortEntry(contentType: "application/x-synthetic");
      SheetIndexEntry docx = SortEntry(contentType: ContentTypes.Docx);
      SheetIndexEntry pdf = SortEntry(contentType: ContentTypes.Pdf);
      OpenSearchSearchService service = await IndexEntriesAsync(client, ct, tiff, unknown, docx, pdf);

      Assert.Equal([docx.Sheet.BundleId, pdf.Sheet.BundleId, tiff.Sheet.BundleId, unknown.Sheet.BundleId], await SortedAsync(service, SearchSort.FileTypeAscending, ct));
      Assert.Equal([tiff.Sheet.BundleId, pdf.Sheet.BundleId, docx.Sheet.BundleId, unknown.Sheet.BundleId], await SortedAsync(service, SearchSort.FileTypeDescending, ct));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_TitleSortOfATwoFileBundle_SortsAndShowsItsFirstFileInBothDirections()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      // An untitled bundle of two files: "zebra.pdf" first in the bundle, "alpha.pdf" after it.
      SheetIndexEntry zebra = SortEntry(fileName: "zebra.pdf");
      SheetIndexEntry alpha = SortEntry(fileName: "alpha.pdf", bundleId: zebra.Sheet.BundleId, position: SheetPositions.After(SheetPositions.First));
      SheetIndexEntry middle = SortEntry(fileName: "mango.pdf");
      OpenSearchSearchService service = await IndexEntriesAsync(client, ct, zebra, alpha, middle);

      SheetSearchResult ascending = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, SheetSearchFilters.None, SearchSort.TitleAscending), [_token], ct);
      Assert.Equal([middle.Sheet.Id, zebra.Sheet.Id], ascending.Hits.Select(h => h.SheetId));
      Assert.Equal("zebra.pdf", ascending.Hits[1].FileName);
      SheetSearchResult descending = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, SheetSearchFilters.None, SearchSort.TitleDescending), [_token], ct);
      Assert.Equal([zebra.Sheet.Id, middle.Sheet.Id], descending.Hits.Select(h => h.SheetId));
    }
  }

  // One sheet with the given sort values, readable with this test's token; a new bundle unless one is given.
  private SheetIndexEntry SortEntry(
    string? title = null,
    string? author = null,
    int? pageCount = null,
    string contentType = ContentTypes.Pdf,
    string? fileName = null,
    Identity? bundleId = null,
    long position = SheetPositions.First)
  {
    long number = Random.Shared.NextInt64(1, 10_000_000);
    SourceFile file = SourceFile.CreateOriginal(
      Identity.FromGuid(Guid.NewGuid()), "blob", fileName ?? "Synthetic Document " + number + ".pdf", contentType, 100, new string('a', SourceFile.ContentHashLength), 1);
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundleId ?? Identity.FromGuid(Guid.NewGuid()), position, file.Id, 0, UploadedAt, TestPrincipals.Alice);
    sheet.SetPageText("sorted page", PageTextSource.TextLayer);
    List<MetadataEntry> metadata = author is null ? [] : [new(FileMetadataKeys.Author, author)];
    return new SheetIndexEntry(sheet, number, file, metadata, [_token], title, PageCount: pageCount);
  }

  private async Task<OpenSearchSearchService> IndexEntriesAsync(HttpClient client, CancellationToken ct, params SheetIndexEntry[] entries)
  {
    OpenSearchSearchService service = TestSearchService.Create(client, _index);
    await service.UpdateAsync(TestBatches.Of(entries), ct);
    int bundles = entries.Select(e => e.Sheet.BundleId).Distinct().Count();
    await SearchUntilAsync(service, string.Empty, [_token], r => r.Total == bundles, ct);
    return service;
  }

  private async Task<List<Identity>> SortedAsync(OpenSearchSearchService service, SearchSort sort, CancellationToken ct) =>
    (await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, SheetSearchFilters.None, sort), [_token], ct)).Hits.Select(h => h.BundleId).ToList();

  private TestBundle Page(string text, string? fileName = null) =>
    TestBundle.Create([_token], text, "filler", PageTextSource.TextLayer, fileName);

  private static PageBarcode Barcode(Sheet sheet, int ordinal, string value) =>
    PageBarcode.Create(sheet.SourceFileId, sheet.SourceIndex, ordinal, BarcodeType.Code128, value, new BarcodeCorners(new(0.1, 0.1), new(0.4, 0.1), new(0.4, 0.2), new(0.1, 0.2)));

  // Indexes the bundles (all readable with this test's token) and waits until search sees them.
  private async Task<OpenSearchSearchService> IndexAsync(HttpClient client, CancellationToken ct, params TestBundle[] bundles)
  {
    OpenSearchSearchService service = TestSearchService.Create(client, _index);
    await service.UpdateAsync(TestBatches.Of(bundles.SelectMany(b => b.Batch.Sheets)), ct);
    await SearchUntilAsync(service, string.Empty, [_token], r => r.Total == bundles.Length, ct);
    return service;
  }

  private static void AssertBundles(SheetSearchResult result, params TestBundle[] expected) =>
    Assert.Equal(
      expected.Select(b => b.Bundle.Id).OrderBy(id => id.Value).ToList(),
      result.Hits.Select(h => h.BundleId).OrderBy(id => id.Value).ToList());

  private static SheetSearchRequest Request(string query) => new(query, 0, 20, SheetSearchFilters.None);

  private static SheetSearchRequest Request(string query, int matchingPages) => new(query, 0, 20, SheetSearchFilters.None, MatchingPages: matchingPages);

  private static async Task<SheetSearchResult> SearchUntilAsync(
    OpenSearchSearchService service, string query, string[] tokens, Func<SheetSearchResult, bool> done, CancellationToken ct)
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

  [ContainerFact]
  public async Task SearchSheetsAsync_UploadedDayInBerlin_FindsAnUploadAt2330UtcTheDayBefore()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      RawBundle bundle = new(_token, null, [], "p-1", new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero));
      await RawSheets.WriteAsync(client, _index, [bundle], ct);
      SheetSearchFilters secondOfDecember = new() { UploadedFrom = new DateOnly(2026, 12, 2), UploadedTo = new DateOnly(2026, 12, 2) };

      SheetSearchResult berlin = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 10, secondOfDecember) { TimeZoneId = "Europe/Berlin" }, [_token], ct);
      SheetSearchResult utc = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 10, secondOfDecember), [_token], ct);

      Assert.Equal(bundle.Id, Assert.Single(berlin.Hits).BundleId.Value);
      Assert.Empty(utc.Hits);
    }
  }

  // The class's alias with the application's mapping behind it (EnsureSchemaAsync changes nothing after the first call).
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

  // GET <index>/_doc/<id>?routing=<bundle>: a document by id, routed like every write.
  private async Task<JsonDocument> GetSourceAsync(HttpClient client, Identity bundleId, string id, CancellationToken ct)
  {
    string url = QueryString.Build(Uri.EscapeDataString(_index) + "/_doc/" + Uri.EscapeDataString(id), new KeyValuePair<string, string>("routing", bundleId.Value.ToString()));
    return JsonDocument.Parse(await client.GetStringAsync(url, ct));
  }

  private static SearchIndexBatch Merge(TestBundle first, TestBundle second) =>
    TestBatches.Of([.. first.Batch.Sheets, .. second.Batch.Sheets]);

  // A bundle of any length from one synthetic PDF, at sparse positions; each sheet carries the tokens
  // tokensOf gives it (by default the bundle's).
  private sealed record LongBundle(Bundle Bundle, IReadOnlyList<Sheet> Sheets, IReadOnlyList<SheetIndexEntry> Entries)
  {
    public static LongBundle Create(string[] tokens, string[] pageTexts, Func<int, string[]>? tokensOf = null)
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
        entries.Add(new SheetIndexEntry(sheet, number, file, [], tokensOf?.Invoke(i) ?? bundle.AllowedAccessTokens, PageCount: pageTexts.Length));
        position = SheetPositions.After(position);
      }

      return new LongBundle(bundle, sheets, entries);
    }
  }

  // A two-page bundle from one synthetic PDF; each sheet carries the bundle's tokens.
  private sealed record TestBundle(Bundle Bundle, Sheet First, Sheet Second, SourceFile File, SearchIndexBatch Batch)
  {
    public static TestBundle Create(
      string[] tokens,
      string firstText,
      string secondText,
      PageTextSource source = PageTextSource.TextLayer,
      string? fileName = null,
      long? documentNumber = null,
      DateTimeOffset? uploadedAt = null,
      IReadOnlyList<MetadataEntry>? metadata = null)
    {
      // The index doesn't require unique numbers; random ones keep bundles apart in failure output.
      long number = documentNumber ?? Random.Shared.NextInt64(1, 10_000_000);
      DateTimeOffset uploaded = uploadedAt ?? UploadedAt;
      IReadOnlyList<MetadataEntry> fileMetadata = metadata ?? [];
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob", fileName ?? "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, new string('a', SourceFile.ContentHashLength), 2);
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, uploaded, TestPrincipals.Alice);
      bundle.SetAccess(AccessEntry.ForTokens(tokens, AccessLevel.Manage, AclSource.Person));
      Sheet first = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First, file.Id, 0, uploaded, TestPrincipals.Alice);
      first.SetPageText(firstText, source);
      Sheet second = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.After(SheetPositions.First), file.Id, 1, uploaded, TestPrincipals.Alice);
      second.SetPageText(secondText, source);
      SearchIndexBatch batch = TestBatches.Of([new SheetIndexEntry(first, number, file, fileMetadata, bundle.AllowedAccessTokens), new SheetIndexEntry(second, number, file, fileMetadata, bundle.AllowedAccessTokens)]);
      return new TestBundle(bundle, first, second, file, batch);
    }
  }
}