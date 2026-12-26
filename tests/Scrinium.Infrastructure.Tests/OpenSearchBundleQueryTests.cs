using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public sealed class OpenSearchBundleQueryTests
{
  private static readonly string[] Tokens = ["user_1"];
  private static readonly string[] Bundles = ["b-1", "b-2"];
  private static readonly string[] NoTokens = [" "];
  private static readonly DateTimeOffset EntryUpload = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset PageUpload = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public void BuildEntriesBody_Words_FiltersOnAccessKindAndTheRequestAndSortsWithoutPosition()
  {
    SheetSearchRequest request = Request("acme warranty") with { Offset = 40, Filters = new SheetSearchFilters { ContentTypes = ["application/pdf"] } };

    JsonObject body = Entries(request);

    Assert.Equal((40, 20), (body["from"]?.GetValue<int>(), body["size"]?.GetValue<int>()));
    Assert.Equal(
      """[{"terms":{"access_tokens":["user_1"]}},{"term":{"entry_kind":"bundle"}},{"terms":{"content_type":["application/pdf"]}}]""",
      body["query"]?["bool"]?["filter"]?.ToJsonString());
    Assert.Equal(OpenSearchMainQuery.Build("acme warranty", OpenSearchFields.BundleTextField).ToJsonString(), body["query"]?["bool"]?["must"]?.ToJsonString());
    Assert.Equal("""[{"_score":{"order":"desc"}},{"bundle_id":{"order":"asc"}}]""", body["sort"]?.ToJsonString());
    Assert.True(body["track_total_hits"]?.GetValue<bool>());
    Assert.Null(body["collapse"]);
    Assert.Null(body["aggs"]);
    Assert.Null(body["highlight"]);
  }

  [Fact]
  public void BuildEntriesBody_TwoWords_AddsTheTitleAndTogetherBonuses()
  {
    JsonArray? should = Entries(Request("acme warranty"))["query"]?["bool"]?["should"]?.AsArray();

    Assert.Equal(2, should?.Count);
    Assert.Equal(OpenSearchMainQuery.BuildTitleBonus("acme warranty")?.ToJsonString(), should?[0]?.ToJsonString());
    Assert.Equal(
      """{"constant_score":{"filter":{"match_phrase":{"bundle_text":{"query":"acme warranty","slop":2000}}},"boost":50}}""",
      should?[1]?.ToJsonString());
  }

  [Theory]
  [InlineData("acme")]
  [InlineData("acme OR warranty")]
  [InlineData("\"acme warranty\"")]
  public void BuildEntriesBody_NoWordsToRankTogether_HasOnlyTheTitleBonus(string query)
  {
    Assert.Single(Entries(Request(query))["query"]?["bool"]?["should"]?.AsArray() ?? []);
  }

  [Fact]
  public void BuildEntriesBody_BlankQuery_MatchesAllWithoutBonuses()
  {
    JsonNode? query = Entries(Request(" "))["query"]?["bool"];

    Assert.Equal("""{"match_all":{}}""", query?["must"]?.ToJsonString());
    Assert.Null(query?["should"]);
  }

  [Fact]
  public void BuildBodies_NoUsableTokens_ReturnNull()
  {
    Assert.Null(OpenSearchBundleQuery.BuildEntriesBody(Request("acme"), SearchQueryTerms.Parse("acme"), NoTokens));
    Assert.Null(OpenSearchBundleQuery.BuildPagesBody("acme", Bundles, 20, NoTokens));
  }

  [Fact]
  public void BuildPagesBody_Bundles_FindsAnyWordOnTheirReadableSheets()
  {
    JsonObject? body = OpenSearchBundleQuery.BuildPagesBody("acme warranty", Bundles, 20, Tokens);

    Assert.Equal(2, body?["size"]?.GetValue<int>());
    Assert.Equal(
      """[{"terms":{"access_tokens":["user_1"]}},{"term":{"entry_kind":"sheet"}},{"terms":{"bundle_id":["b-1","b-2"]}}]""",
      body?["query"]?["bool"]?["filter"]?.ToJsonString());
    JsonNode? words = body?["query"]?["bool"]?["must"]?["simple_query_string"];
    Assert.Equal(("acme warranty", "or"), (words?["query"]?.GetValue<string>(), words?["default_operator"]?.GetValue<string>()));
    Assert.Equal("""["page_text","barcodes"]""", words?["fields"]?.ToJsonString());
    Assert.Equal(OpenSearchSearchService.BuildMatchingPagesInnerHits(20, true)?.ToJsonString(), body?["collapse"]?["inner_hits"]?.ToJsonString());
    Assert.NotNull(body?["highlight"]);
  }

  [Fact]
  public void BuildPagesBody_NoMatchingPagesAsked_CollapsesWithoutInnerHits()
  {
    Assert.Equal("""{"field":"bundle_id"}""", OpenSearchBundleQuery.BuildPagesBody("acme", Bundles, 0, Tokens)?["collapse"]?.ToJsonString());
  }

  [Fact]
  public void BuildPagesBody_BlankTextOrNoBundles_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchBundleQuery.BuildPagesBody(" ", Bundles, 20, Tokens));
    Assert.Throws<ArgumentException>(() => OpenSearchBundleQuery.BuildPagesBody("acme", [], 20, Tokens));
  }

  [Fact]
  public void KindFilter_Blank_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchBundleQuery.KindFilter(" "));
  }

  [Theory]
  [InlineData(SearchSort.Relevance, true)]
  [InlineData(SearchSort.PagesAscending, true)]
  [InlineData(SearchSort.DocumentNumberDescending, true)]
  [InlineData(SearchSort.UploadedNewest, false)]
  [InlineData(SearchSort.TitleAscending, false)]
  [InlineData(SearchSort.AuthorAscending, false)]
  [InlineData(SearchSort.FileTypeAscending, false)]
  public void Merge_BundleWithAPageHit_TakesThePageAndItsFileFactsUnlessSortedByThem(SearchSort sort, bool pageFacts)
  {
    SheetSearchHit entry = Hit(1024) with { FileName = "first.pdf", UploadedAt = EntryUpload, Title = "Lease", PageCount = 9 };
    IReadOnlyList<SearchSnippetPart> snippet = [new("acme", true)];
    SheetSearchHit page = Hit(3072) with { BundleId = entry.BundleId, FileName = "second.pdf", UploadedAt = PageUpload, Snippet = snippet, MatchingSheetCount = 2 };

    SheetSearchHit merged = Assert.Single(Merge(Request("acme", sort), [entry], [page]).Hits);

    Assert.Equal((page.SheetId, 3072L, 2L), (merged.SheetId, merged.Position, merged.MatchingSheetCount));
    Assert.Same(snippet, merged.Snippet);
    Assert.Equal(pageFacts ? ("second.pdf", PageUpload) : ("first.pdf", EntryUpload), (merged.FileName, merged.UploadedAt));
    Assert.Equal(("Lease", 9), (merged.Title, merged.PageCount));
  }

  [Theory]
  [InlineData("acme", 20, 0L)]
  [InlineData("", 20, 9L)]
  [InlineData("-draft", 20, 9L)]
  [InlineData("acme", 0, null)]
  public void Merge_BundleWithoutAPageHit_KeepsItsFirstPageAndCountsNoneOrEveryPage(string query, int matchingPages, long? expected)
  {
    SheetSearchHit entry = Hit(1024) with { PageCount = 9 };

    SheetSearchHit merged = Assert.Single(Merge(Request(query) with { MatchingPages = matchingPages }, [entry], []).Hits);

    Assert.Equal((entry.SheetId, expected), (merged.SheetId, merged.MatchingSheetCount));
    Assert.Null(merged.Snippet);
  }

  [Fact]
  public void Merge_SeveralBundles_KeepsTheEntriesOrderAndTotal()
  {
    SheetSearchHit first = Hit(1024);
    SheetSearchHit second = Hit(1024);

    SheetSearchResult merged = Merge(Request("acme"), [first, second], [Hit(2048) with { BundleId = second.BundleId }, Hit(2048) with { BundleId = first.BundleId }]);

    Assert.Equal([first.BundleId, second.BundleId], merged.Hits.Select(h => h.BundleId));
    Assert.Equal(77, merged.Total);
  }

  private static SheetSearchResult Merge(SheetSearchRequest request, IReadOnlyList<SheetSearchHit> entries, IReadOnlyList<SheetSearchHit> pages) =>
    OpenSearchBundleQuery.Merge(request, SearchQueryTerms.Parse(request.Query), SheetSearchResult.Empty with { Hits = entries, Total = 77 }, pages);

  private static JsonObject Entries(SheetSearchRequest request) =>
    Assert.IsType<JsonObject>(OpenSearchBundleQuery.BuildEntriesBody(request, SearchQueryTerms.Parse(request.Query), Tokens));

  private static SheetSearchRequest Request(string query, SearchSort sort = SearchSort.Relevance) =>
    new(query, 0, 20, SheetSearchFilters.None, sort, MatchingPages: 20);

  private static SheetSearchHit Hit(long position) =>
    new(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), position, 7);
}