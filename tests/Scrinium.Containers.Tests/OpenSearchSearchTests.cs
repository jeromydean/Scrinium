using System.Text.Json;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Containers.Tests;

// OpenSearchSearchService on a real node (SEARCH-12 spike): the same cases as SolrSearchTests. Access is
// the sheets' own access_tokens (D8), one hit per bundle comes from collapse, and the search box text goes
// through simple_query_string. Cases whose result differs from Solr's say so; docs/OPENSEARCH_EVALUATION.md
// lists them. The tests share an index; each uses its own token and its own word.
public sealed class OpenSearchSearchTests
{
  private static readonly TimeSpan CommitWait = TimeSpan.FromSeconds(10);
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  // Each is searched as text: no parser switch, no embedded query, no field syntax.
  private static readonly string[] Attempts = ["{!lucene}*:*", "_query_:\"{!lucene}*:*\"", "allowed_access_tokens:*"];

  // Solr finds nothing for each; simple_query_string ignores the operator and finds the page.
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
      OpenSearchSearchService service = new(client, _index);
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
      OpenSearchSearchService service = new(client, _index);
      TestBundle bundle = TestBundle.Create([_token], "Scanned letter", "Scanned page reads " + _word, PageTextSource.Ocr);

      await service.UpdateAsync(bundle.Batch, ct);

      SheetSearchResult result = await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);
      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal(bundle.Second.Id, hit.SheetId);
      Assert.Contains(hit.Snippet ?? [], part => part.Match && part.Text.Contains(_word, StringComparison.OrdinalIgnoreCase));
      using (JsonDocument doc = await GetSourceAsync(client, bundle.Bundle.Id, SolrDocumentIds.ForSheet(bundle.Bundle.Id, bundle.Second.Id), ct))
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
      OpenSearchSearchService service = new(client, _index);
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
  public async Task UpdateAsync_AclChangedOnTheBundleDocumentOnly_SheetsKeepTheirOldTokens()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = new(client, _index);
      string newToken = _token + "-new";
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "More");
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      // Differs from Solr, on purpose for now (the known gap of SEARCH-12 step 0): search reads the sheets'
      // own tokens, and an ACL change rewrites only the bundle document until SEC-2 re-indexes the sheets.
      bundle.Bundle.SetAllowedAccessTokens([newToken]);
      await service.UpdateAsync(new SearchIndexBatch([], [bundle.Bundle], [], []), ct);
      await SearchUntilAsync(service, _word, [_token, newToken], r => r.Total == 1, ct);

      SheetSearchResult oldToken = await service.SearchSheetsAsync(Request(_word), [_token], ct);
      SheetSearchResult newTokenResult = await service.SearchSheetsAsync(Request(_word), [newToken], ct);
      Assert.Equal(1, oldToken.Total);
      Assert.Equal(0, newTokenResult.Total);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_AclChangedAndSheetsReindexed_TheBundlesSheetsFollowTheNewTokensTogether()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = new(client, _index);
      string newToken = _token + "-new";
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "Second page about " + _word);
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      // What SEC-2's "re-index the bundle" message will send: the bundle and every sheet with the new tokens.
      bundle.Bundle.SetAllowedAccessTokens([newToken]);
      SearchIndexBatch reindex = new(
        [
          new SheetIndexEntry(bundle.First, bundle.Bundle.DocumentNumber, bundle.File, [], bundle.Bundle.AllowedAccessTokens),
          new SheetIndexEntry(bundle.Second, bundle.Bundle.DocumentNumber, bundle.File, [], bundle.Bundle.AllowedAccessTokens),
        ],
        [bundle.Bundle],
        [],
        []);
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
      OpenSearchSearchService service = new(client, _index);
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "More");
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      using (JsonDocument doc = await GetSourceAsync(client, bundle.Bundle.Id, SolrDocumentIds.ForSheet(bundle.Bundle.Id, bundle.First.Id), ct))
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
      OpenSearchSearchService service = new(client, _index);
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
      OpenSearchSearchService service = new(client, _index);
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
  public async Task UpdateAsync_BundleDeleteWithoutItsSheets_LeavesTheSheetsFoundUntilTheyAreDeleted()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = new(client, _index);
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "More");
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      // Differs from Solr, where the join hides the sheets of a deleted bundle document. Here each sheet
      // carries its own tokens, so it stays found until its own delete arrives (the indexer sends one for
      // every sheet that leaves; RET-1 must delete a bundle's sheets with it).
      await service.UpdateAsync(new SearchIndexBatch([], [], [], [bundle.Bundle.Id]), ct);
      await RefreshAsync(client, ct);
      SheetSearchResult afterBundleDelete = await service.SearchSheetsAsync(Request(_word), [_token], ct);
      Assert.Equal(1, afterBundleDelete.Total);

      await service.UpdateAsync(
        new SearchIndexBatch([], [], [new SheetDocumentKey(bundle.Bundle.Id, bundle.First.Id), new SheetDocumentKey(bundle.Bundle.Id, bundle.Second.Id)], []),
        ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 0, ct);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_SheetMovedToAnotherBundle_IsFoundOnceUnderItsNewBundle()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      OpenSearchSearchService service = new(client, _index);
      TestBundle source = TestBundle.Create([_token], "First page", "Second page with " + _word);
      TestBundle target = TestBundle.Create([_token], "Other first page", "Other second page");
      await service.UpdateAsync(Merge(source, target), ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1 && r.Hits[0].BundleId == source.Bundle.Id, ct);

      // What the consumer sends for a move: the sheet under its new bundle, and its old document deleted.
      Identity oldBundleId = source.Second.BundleId;
      source.Second.MoveTo(target.Bundle.Id, target.Second.Position + SheetPositions.Step);
      SheetIndexEntry moved = new(source.Second, target.Bundle.DocumentNumber, source.File, [], target.Bundle.AllowedAccessTokens);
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
      OpenSearchSearchService service = new(client, _index);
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
      OpenSearchSearchService service = new(client, _index);
      TestBundle bundle = TestBundle.Create([_token], "Page about " + _word, "More");
      await service.UpdateAsync(bundle.Batch, ct);
      await SearchUntilAsync(service, _word, [_token], r => r.Total == 1, ct);

      await new OpenSearchIndexInitializer(client, _index).ResetAsync(ct);

      // The reset deletes and recreates the index, so it is empty at once.
      using (JsonDocument doc = JsonDocument.Parse(await client.GetStringAsync(Uri.EscapeDataString(_index) + "/_count", ct)))
      {
        Assert.Equal(0, doc.RootElement.GetProperty("count").GetInt64());
      }
    }
  }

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

      // Differs from Solr ({invoice, receipt, memo}): simple_query_string reads left to right, so this is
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

      // Differs from Solr (only black-or-white.pdf): every English stop word, "or" included, is dropped from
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
      OpenSearchSearchService service = new(client, _index);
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
      OpenSearchSearchService service = new(client, _index);
      await service.UpdateAsync(Merge(mine, theirs), ct);
      await SearchUntilAsync(service, string.Empty, [_token, otherToken], r => r.Total == 2, ct);

      // Differs from Solr, where edismax matches everything for *:*: simple_query_string has no match-all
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

      // Differs from Solr (nothing found): an operator with nothing on one side is ignored.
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
        UploadedBy = ["test-uploader"],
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

  // Makes every write so far searchable now, instead of waiting for the next refresh.
  private async Task RefreshAsync(HttpClient client, CancellationToken ct)
  {
    using (HttpResponseMessage response = await client.PostAsync(Uri.EscapeDataString(_index) + "/_refresh", null, ct))
    {
      response.EnsureSuccessStatusCode();
    }
  }

  private TestBundle Page(string text, string? fileName = null) =>
    TestBundle.Create([_token], text, "filler", PageTextSource.TextLayer, fileName);

  // Indexes the bundles (all readable with this test's token) and waits until search sees them.
  private async Task<OpenSearchSearchService> IndexAsync(HttpClient client, CancellationToken ct, params TestBundle[] bundles)
  {
    OpenSearchSearchService service = new(client, _index);
    await service.UpdateAsync(new SearchIndexBatch([.. bundles.SelectMany(b => b.Batch.Sheets)], [.. bundles.Select(b => b.Bundle)], [], []), ct);
    await SearchUntilAsync(service, string.Empty, [_token], r => r.Total == bundles.Length, ct);
    return service;
  }

  private static void AssertBundles(SheetSearchResult result, params TestBundle[] expected) =>
    Assert.Equal(
      expected.Select(b => b.Bundle.Id).OrderBy(id => id.Value).ToList(),
      result.Hits.Select(h => h.BundleId).OrderBy(id => id.Value).ToList());

  private static SheetSearchRequest Request(string query) => new(query, 0, 20, SheetSearchFilters.None);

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

  // The class's index with the application's mapping (EnsureSchemaAsync changes nothing after the first call).
  private async Task<HttpClient> ClientAsync(CancellationToken ct)
  {
    OpenSearchTestIndex index = await _openSearch.IndexForAsync(GetType(), ct);
    _index = index.Name;
    HttpClient client = index.CreateClient();
    try
    {
      await new OpenSearchIndexInitializer(client, _index).EnsureSchemaAsync(ct);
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
    new([.. first.Batch.Sheets, .. second.Batch.Sheets], [first.Bundle, second.Bundle], [], []);

  // A two-page bundle from one synthetic PDF: the bundle document holds the ACL, the sheets the text.
  private sealed record TestBundle(Bundle Bundle, Sheet First, Sheet Second, SourceFile File, SearchIndexBatch Batch)
  {
    public static TestBundle Create(
      string[] tokens, string firstText, string secondText, PageTextSource source = PageTextSource.TextLayer, string? fileName = null)
    {
      // The index doesn't require unique numbers; random ones keep bundles apart in failure output.
      long number = Random.Shared.NextInt64(1, 10_000_000);
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob", fileName ?? "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, new string('a', SourceFile.ContentHashLength), 2);
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, UploadedAt, "test-uploader");
      bundle.SetAllowedAccessTokens(tokens);
      Sheet first = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First, file.Id, 0, UploadedAt, "test-uploader");
      first.SetPageText(firstText, source);
      Sheet second = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.After(SheetPositions.First), file.Id, 1, UploadedAt, "test-uploader");
      second.SetPageText(secondText, source);
      SearchIndexBatch batch = new([new SheetIndexEntry(first, number, file, [], bundle.AllowedAccessTokens), new SheetIndexEntry(second, number, file, [], bundle.AllowedAccessTokens)], [bundle], [], []);
      return new TestBundle(bundle, first, second, file, batch);
    }
  }
}