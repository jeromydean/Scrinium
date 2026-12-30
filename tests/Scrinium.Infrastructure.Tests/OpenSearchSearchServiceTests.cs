using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchSearchServiceTests
{
  private const string EmptyResponse = """{"hits":{"hits":[]},"aggregations":{"bundles":{"value":0}}}""";

  private static readonly Uri Node = new("http://opensearch.test/");
  private static readonly string[] Tokens = ["user_1"];
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public async Task SearchSheetsAsync_Response_ReadsTheTotalHitFieldsAndSnippet()
  {
    Guid id = Guid.NewGuid();
    Guid bundle = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$$"""
      {"hits":{"total":{"value":7,"relation":"eq"},"hits":[{"_id":"{{{{bundle}}}}!{{{{id}}}}","_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{bundle}}}}","position":2048,"doc_number":10423,
        "file_name":"Invoice_2024-03.pdf","content_type":"application/pdf","uploaded_at":"2026-12-19T10:00:00.000Z",
        "file_title":"March invoice","file_author":"Alex Morgan"},
        "highlight":{"page_text":["the \uE000invoice\uE001 total"]}}]},
       "aggregations":{"bundles":{"value":7}}}
      """);
    OpenSearchSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync(Request("invoice"), Tokens, TestContext.Current.CancellationToken);

    Assert.Equal(7, result.Total);
    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Equal(new Identity(id), hit.SheetId);
    Assert.Equal(new Identity(bundle), hit.BundleId);
    Assert.Equal(2048, hit.Position);
    Assert.Equal(10423, hit.DocumentNumber);
    Assert.Equal("Invoice_2024-03.pdf", hit.FileName);
    Assert.Equal("application/pdf", hit.ContentType);
    Assert.Equal(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero), hit.UploadedAt);
    Assert.Equal([new("the ", false), new("invoice", true), new(" total", false)], hit.Snippet);
    Assert.Equal("March invoice", hit.FileTitle);
    Assert.Equal("Alex Morgan", hit.FileAuthor);
  }

  [Fact]
  public async Task SearchSheetsAsync_HitWithoutHighlight_HasNoSnippetAndMissingFieldsAreNull()
  {
    Guid id = Guid.NewGuid();
    Guid bundle = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$$"""
      {"hits":{"hits":[{"_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{bundle}}}}","position":1024}}]},"aggregations":{"bundles":{"value":1}}}
      """);

    SheetSearchResult result = await CreateService(handler).SearchSheetsAsync(Request("smoke"), Tokens, TestContext.Current.CancellationToken);

    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Null(hit.Snippet);
    Assert.Null(hit.FileName);
    Assert.Null(hit.DocumentNumber);
    Assert.Null(hit.UploadedAt);
    Assert.Null(hit.FileTitle);
    Assert.Null(hit.FileAuthor);
    Assert.Null(hit.Title);
    Assert.Null(hit.DocumentTypeId);
    Assert.Null(hit.TagIds);
  }

  [Fact]
  public async Task SearchSheetsAsync_HitWithProperties_ReadsTitleTypeAndTagIdsAndSkipsValuesThatArentIds()
  {
    Guid id = Guid.NewGuid();
    Guid bundle = Guid.NewGuid();
    Guid type = Guid.NewGuid();
    Guid tag = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$$"""
      {"hits":{"hits":[{"_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{bundle}}}}","position":1024,
        "title":"Signed lease","document_type":"{{{{type}}}}","tags":["{{{{tag}}}}","not-an-id"]}}]},"aggregations":{"bundles":{"value":1}}}
      """);

    SheetSearchResult result = await CreateService(handler).SearchSheetsAsync(Request("lease"), Tokens, TestContext.Current.CancellationToken);

    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Equal("Signed lease", hit.Title);
    Assert.Equal(new Identity(type), hit.DocumentTypeId);
    Assert.Equal([new Identity(tag)], hit.TagIds);
  }

  [Theory]
  [InlineData(""","page_count":12""", 12)]
  [InlineData("", null)]
  public async Task SearchSheetsAsync_Hit_ReadsThePageCountWhenIndexed(string pageCountField, int? expected)
  {
    Guid id = Guid.NewGuid();
    Guid bundle = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$$"""
      {"hits":{"hits":[{"_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{bundle}}}}","position":1024{{{{pageCountField}}}}}}]},"aggregations":{"bundles":{"value":1}}}
      """);

    SheetSearchResult result = await CreateService(handler).SearchSheetsAsync(Request("lease"), Tokens, TestContext.Current.CancellationToken);

    Assert.Equal(expected, Assert.Single(result.Hits).PageCount);
  }

  [Fact]
  public async Task SearchSheetsAsync_WithinOnePage_SendsOneSearchOfTheSheetsWithCollapseSortAndCardinality()
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);

    await CreateService(handler).SearchSheetsAsync(new SheetSearchRequest("acme", 40, 20, SheetSearchFilters.None) { WithinOnePage = true }, Tokens, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Post, method);
    Assert.Equal("http://opensearch.test/scrinium/_search", uri.ToString());
    JsonNode json = JsonNode.Parse(body!)!; // The service always sends a body.
    Assert.Equal(40, json["from"]?.GetValue<int>());
    Assert.Equal(20, json["size"]?.GetValue<int>());
    Assert.Equal("""[{"terms":{"access_tokens":["user_1"]}},{"term":{"entry_kind":"sheet"}}]""", json["query"]?["bool"]?["filter"]?.ToJsonString());
    Assert.Equal("acme", json["query"]?["bool"]?["must"]?["simple_query_string"]?["query"]?.GetValue<string>());
    Assert.Equal("""{"field":"bundle_id"}""", json["collapse"]?.ToJsonString());
    Assert.Equal("""[{"_score":{"order":"desc"}},{"bundle_id":{"order":"asc"}},{"position":{"order":"asc"}}]""", json["sort"]?.ToJsonString());
    Assert.Equal("""{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":40000}}}""", json["aggs"]?.ToJsonString());
    Assert.False(json["track_total_hits"]?.GetValue<bool>());
    Assert.Equal(160, json["highlight"]?["fields"]?["page_text"]?["fragment_size"]?.GetValue<int>());
    Assert.Equal("\uE000", json["highlight"]?["pre_tags"]?[0]?.GetValue<string>());
  }

  [Fact]
  public async Task SearchSheetsAsync_Words_SearchesTheEntriesThenThePagesOfTheBundlesFoundAndJoinsThem()
  {
    Guid bundle = Guid.NewGuid();
    Guid other = Guid.NewGuid();
    Guid first = Guid.NewGuid();
    Guid best = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue($$$$"""
      {"took":7,"hits":{"total":{"value":31,"relation":"eq"},"hits":[
        {"_source":{"sheet_id":"{{{{first}}}}","bundle_id":"{{{{bundle}}}}","position":1024,"doc_number":5}},
        {"_source":{"sheet_id":"{{{{other}}}}","bundle_id":"{{{{other}}}}","position":1024,"doc_number":6}}]}}
      """);
    handler.ResponseBodies.Enqueue($$$$"""
      {"took":4,"hits":{"hits":[{"_source":{"sheet_id":"{{{{best}}}}","bundle_id":"{{{{bundle}}}}","position":3072}}]}}
      """);

    SheetSearchResult result = await CreateService(handler).SearchSheetsAsync(Request("acme warranty"), Tokens, TestContext.Current.CancellationToken);

    Assert.Equal((31L, 11L), (result.Total, result.TookMs));
    Assert.Equal([(new Identity(best), 3072L), (new Identity(other), 1024L)], result.Hits.Select(h => (h.SheetId, h.Position)));
    Assert.All(handler.Requests, r => Assert.Equal("http://opensearch.test/scrinium/_search", r.Uri.ToString()));
    List<string?> filters = [.. handler.Requests.Select(r => JsonNode.Parse(r.Body ?? "null")?["query"]?["bool"]?["filter"]?.ToJsonString())];
    Assert.Equal(
      [
        """[{"terms":{"access_tokens":["user_1"]}},{"term":{"entry_kind":"bundle"}}]""",
        "[{\"terms\":{\"access_tokens\":[\"user_1\"]}},{\"term\":{\"entry_kind\":\"sheet\"}},{\"terms\":{\"bundle_id\":[\"" + bundle + "\",\"" + other + "\"]}}]",
      ],
      filters);
  }

  [Theory]
  [InlineData("")]
  [InlineData("-draft")]
  public async Task SearchSheetsAsync_NothingToFindOnAPage_SendsOnlyTheEntriesRequest(string query)
  {
    Guid id = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$$"""
      {"hits":{"total":{"value":1},"hits":[{"_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{id}}}}","position":1024,"page_count":3}}]}}
      """);

    SheetSearchResult result = await CreateService(handler).SearchSheetsAsync(Request(query) with { MatchingPages = 20 }, Tokens, TestContext.Current.CancellationToken);

    Assert.Single(handler.Requests);
    Assert.Equal(3, Assert.Single(result.Hits).MatchingSheetCount);
  }

  [Fact]
  public async Task SearchSheetsAsync_NoBundleFound_DoesNotAskForPages()
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);

    await CreateService(handler).SearchSheetsAsync(Request("acme"), Tokens, TestContext.Current.CancellationToken);

    Assert.Single(handler.Requests);
  }

  [Theory]
  [InlineData(false, "2026-12-19T10:00:00Z")]
  [InlineData(true, "2026-12-01T10:00:00Z")]
  public void ParseEntriesResponse_SeveralUploadsAndFiles_ReadsTheNewestOrOldestUploadAndTheFirstFile(bool oldest, string expected)
  {
    Guid id = Guid.NewGuid();
    string json = $$$$"""
      {"hits":{"total":{"value":1},"hits":[{"_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{id}}}}","position":1,
        "file_name":["a.pdf","b.pdf"],"uploaded_at":["2026-12-03T10:00:00.000Z","2026-12-19T10:00:00.000Z","2026-12-01T10:00:00.000Z"]}}]}}
      """;

    SheetSearchHit hit = Assert.Single(OpenSearchSearchService.ParseEntriesResponse(json, oldest).Hits);

    Assert.Equal("a.pdf", hit.FileName);
    Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), hit.UploadedAt);
  }

  [Theory]
  [InlineData(20)]
  [InlineData(1000)]
  public void BuildSheetSearchBody_MatchingPagesWithQuery_AddsInnerHitsOfThatSizeSortedByPosition(int pages)
  {
    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(new SheetSearchRequest("acme", 0, 20, SheetSearchFilters.None, MatchingPages: pages), Tokens);

    Assert.Equal(
      "{\"field\":\"bundle_id\",\"inner_hits\":{\"name\":\"pages\",\"size\":" + pages + ",\"_source\":[\"sheet_id\",\"position\"],\"sort\":[{\"position\":{\"order\":\"asc\"}}]}}",
      body?["collapse"]?.ToJsonString());
  }

  [Fact]
  public void BuildSheetSearchBody_NoMatchingPages_CollapsesWithoutInnerHits()
  {
    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(new SheetSearchRequest("acme", 0, 20, SheetSearchFilters.None, MatchingPages: 0), Tokens);

    Assert.Equal("""{"field":"bundle_id"}""", body?["collapse"]?.ToJsonString());
  }

  [Fact]
  public void BuildSheetSearchBody_MatchingPagesWithBlankQuery_AsksOnlyForTheCount()
  {
    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(new SheetSearchRequest(" ", 0, 20, SheetSearchFilters.None, MatchingPages: 20), Tokens);

    Assert.Equal("""{"name":"pages","size":0,"_source":false}""", body?["collapse"]?["inner_hits"]?.ToJsonString());
  }

  [Fact]
  public void BuildMatchingPagesInnerHits_NegativePages_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchSearchService.BuildMatchingPagesInnerHits(-1, true));
  }

  [Fact]
  public async Task SearchSheetsAsync_NegativeMatchingPages_ThrowsArgumentOutOfRangeException()
  {
    OpenSearchSearchService service = CreateService(new RecordingHttpMessageHandler(EmptyResponse));

    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
      () => service.SearchSheetsAsync(new SheetSearchRequest("x", 0, 10, SheetSearchFilters.None, MatchingPages: -1), Tokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public void ParseSearchResponse_InnerHits_ReadsMatchingSheetsInOrderAndTheirCount()
  {
    Guid id = Guid.NewGuid();
    Guid bundle = Guid.NewGuid();
    Guid second = Guid.NewGuid();
    Guid fifth = Guid.NewGuid();
    string json = $$$$$"""
      {"took":12,"hits":{"total":{"value":3,"relation":"eq"},"hits":[{"_source":{"sheet_id":"{{{{{id}}}}}","bundle_id":"{{{{{bundle}}}}}","position":2048},
        "inner_hits":{"pages":{"hits":{"total":{"value":9,"relation":"eq"},"hits":[
          {"_source":{"sheet_id":"{{{{{second}}}}}","position":2048}},{"_source":{"sheet_id":"{{{{{fifth}}}}}","position":5120}}]}}}}]},
       "aggregations":{"bundles":{"value":1}}}
      """;

    SheetSearchResult result = OpenSearchSearchService.ParseSearchResponse(json);

    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Equal([new MatchingSheet(new Identity(second), 2048), new MatchingSheet(new Identity(fifth), 5120)], hit.MatchingSheets);
    Assert.Equal(9, hit.MatchingSheetCount);
  }

  [Fact]
  public void ParseSearchResponse_InnerHitsWithoutSheets_HasOnlyTheCount()
  {
    Guid id = Guid.NewGuid();
    string json = $$$$$"""
      {"hits":{"hits":[{"_source":{"sheet_id":"{{{{{id}}}}}","bundle_id":"{{{{{id}}}}}","position":1},
        "inner_hits":{"pages":{"hits":{"total":{"value":4,"relation":"eq"},"hits":[]}}}}]},"aggregations":{"bundles":{"value":1}}}
      """;

    SheetSearchHit hit = Assert.Single(OpenSearchSearchService.ParseSearchResponse(json).Hits);

    Assert.Null(hit.MatchingSheets);
    Assert.Equal(4, hit.MatchingSheetCount);
  }

  [Fact]
  public void ParseSearchResponse_NoInnerHits_LeavesMatchingSheetsAndCountNull()
  {
    Guid id = Guid.NewGuid();
    string json = $$$$"""{"hits":{"hits":[{"_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{id}}}}","position":1}}]},"aggregations":{"bundles":{"value":1}}}""";

    SheetSearchHit hit = Assert.Single(OpenSearchSearchService.ParseSearchResponse(json).Hits);

    Assert.Null(hit.MatchingSheets);
    Assert.Null(hit.MatchingSheetCount);
  }

  [Theory]
  [InlineData("""{"took":213,"hits":{"hits":[]},"aggregations":{"bundles":{"value":9}}}""", 9L, 213L)]
  [InlineData("""{"hits":{"hits":[]}}""", 0L, 0L)]
  public void ParseSearchResponse_TotalAndTook_ReadsTheBundleCountAndTook(string json, long total, long took)
  {
    SheetSearchResult result = OpenSearchSearchService.ParseSearchResponse(json);

    Assert.Equal((total, took), (result.Total, result.TookMs));
  }

  [Theory]
  [InlineData("""{"took":213,"hits":{"total":{"value":3912,"relation":"eq"},"hits":[]}}""", 3912L, 213L)]
  [InlineData("""{"hits":{"total":null,"hits":[]}}""", 0L, 0L)]
  public void ParseEntriesResponse_TotalAndTook_ReadsTheHitTotalAndTook(string json, long total, long took)
  {
    SheetSearchResult result = OpenSearchSearchService.ParseEntriesResponse(json, oldestUpload: false);

    Assert.Equal((total, took), (result.Total, result.TookMs));
  }

  [Fact]
  public void BuildSheetSearchBody_Always_AsksForTheHitFieldsIncludingTitleAndAuthor()
  {
    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(Request("x"), Tokens);

    Assert.NotNull(body);
    Assert.Equal(
      """["sheet_id","bundle_id","position","doc_number","file_name","content_type","uploaded_at","file_title","file_author","title","document_type","tags","page_count","status","assigned_to","document_date","due_date","expires_date"]""",
      body["_source"]?.ToJsonString());
  }

  [Theory]
  [InlineData(SearchSort.Relevance, true, """{"_score":{"order":"desc"}}""")]
  [InlineData(SearchSort.Relevance, false, """{"uploaded_at":{"order":"desc","missing":"_last"}}""")]
  [InlineData(SearchSort.UploadedNewest, true, """{"uploaded_at":{"order":"desc","missing":"_last"}}""")]
  [InlineData(SearchSort.UploadedOldest, true, """{"uploaded_at":{"order":"asc","missing":"_last"}}""")]
  [InlineData(SearchSort.DocumentNumberAscending, true, """{"doc_number":{"order":"asc","missing":"_last"}}""")]
  [InlineData(SearchSort.DocumentNumberDescending, true, """{"doc_number":{"order":"desc","missing":"_last"}}""")]
  [InlineData(SearchSort.TitleAscending, true, """{"sort_title":{"order":"asc","missing":"_last"}}""")]
  [InlineData(SearchSort.TitleDescending, true, """{"sort_title":{"order":"desc","missing":"_last"}}""")]
  [InlineData(SearchSort.AuthorAscending, true, """{"sort_author":{"order":"asc","missing":"_last"}}""")]
  [InlineData(SearchSort.AuthorDescending, true, """{"sort_author":{"order":"desc","missing":"_last"}}""")]
  [InlineData(SearchSort.PagesAscending, true, """{"page_count":{"order":"asc","missing":"_last"}}""")]
  [InlineData(SearchSort.PagesDescending, true, """{"page_count":{"order":"desc","missing":"_last"}}""")]
  [InlineData(SearchSort.FileTypeAscending, true, """{"file_type":{"order":"asc","missing":"_last"}}""")]
  [InlineData(SearchSort.FileTypeDescending, true, """{"file_type":{"order":"desc","missing":"_last"}}""")]
  [InlineData(SearchSort.DueAscending, true, """{"due_date":{"order":"asc","missing":"_last"}}""")]
  [InlineData(SearchSort.DueDescending, true, """{"due_date":{"order":"desc","missing":"_last"}}""")]
  [InlineData(SearchSort.DocumentDateAscending, true, """{"document_date":{"order":"asc","missing":"_last"}}""")]
  [InlineData(SearchSort.DocumentDateDescending, true, """{"document_date":{"order":"desc","missing":"_last"}}""")]
  public void BuildSort_Order_PutsItsFieldFirstThenBundleAndPosition(SearchSort sort, bool hasQuery, string first)
  {
    JsonArray clauses = OpenSearchSearchService.BuildSort(sort, hasQuery);

    Assert.Equal("[" + first + """,{"bundle_id":{"order":"asc"}},{"position":{"order":"asc"}}]""", clauses.ToJsonString());
  }

  [Fact]
  public void BuildSheetSearchBody_SortAndBlankQuery_UsesTheSortClauses()
  {
    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(new SheetSearchRequest(" ", 0, 20, SheetSearchFilters.None, SearchSort.DocumentNumberAscending), Tokens);

    Assert.Equal(OpenSearchSearchService.BuildSort(SearchSort.DocumentNumberAscending, false).ToJsonString(), body?["sort"]?.ToJsonString());
  }

  [Fact]
  public void BuildSort_UnknownOrder_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchSearchService.BuildSort((SearchSort)99, true));
  }

  [Fact]
  public void BuildSheetSearchBody_BlankQuery_MatchesAllWithoutHighlight()
  {
    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(Request("  "), Tokens);

    Assert.NotNull(body);
    Assert.Equal("""{"match_all":{}}""", body["query"]?["bool"]?["must"]?.ToJsonString());
    Assert.Null(body["highlight"]);
    Assert.Null(body["query"]?["bool"]?["should"]);
  }

  [Fact]
  public void BuildSheetSearchBody_Query_AddsTheTitleBonusAsShould()
  {
    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(Request("acme OR beta"), Tokens);

    Assert.NotNull(body);
    Assert.Equal(OpenSearchMainQuery.BuildTitleBonus("acme OR beta")?.ToJsonString(), body["query"]?["bool"]?["should"]?[0]?.ToJsonString());
  }

  [Fact]
  public void BuildSheetSearchBody_DuplicateAndBlankTokens_SendsEachUsableTokenOnce()
  {
    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(Request("x"), ["user_1", " ", "user_1", "dept_a"]);

    Assert.Equal("""{"terms":{"access_tokens":["user_1","dept_a"]}}""", body?["query"]?["bool"]?["filter"]?[0]?.ToJsonString());
  }

  [Theory]
  [MemberData(nameof(NoUsableTokens))]
  public async Task SearchSheetsAsync_NoUsableTokens_ReturnsEmptyWithoutARequest(string[] tokens)
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);

    SheetSearchResult result = await CreateService(handler).SearchSheetsAsync(Request("x"), tokens, TestContext.Current.CancellationToken);

    Assert.Same(SheetSearchResult.Empty, result);
    Assert.Empty(handler.Requests);
  }

  public static TheoryData<string[]> NoUsableTokens => new([], [""], [" ", "\t"]);

  [Fact]
  public void BuildFilters_EveryFilter_OneClauseEachInApiOrder()
  {
    SheetSearchFilters filters = new()
    {
      DocumentNumbers = [5, 5, 9],
      ContentTypes = ["application/pdf"],
      FileName = "acme invoice",
      Author = "Doe",
      CreatedFrom = new DateOnly(2024, 1, 1),
      CreatedTo = new DateOnly(2024, 1, 31),
      UploadedTo = new DateOnly(2026, 12, 19),
      UploadedBy = ["alice"],
      FileMeta = [new("dept", "a=b")],
    };

    List<string> clauses = OpenSearchSearchService.BuildFilters(filters).Select(f => f.ToJsonString()).ToList();

    Assert.Equal(
      [
        """{"terms":{"doc_number":[5,9]}}""",
        """{"terms":{"content_type":["application/pdf"]}}""",
        """{"match":{"file_name":{"query":"acme invoice","operator":"and"}}}""",
        """{"match":{"file_author":{"query":"Doe","operator":"and"}}}""",
        """{"range":{"file_created":{"format":"strict_date","gte":"2024-01-01","lte":"2024-01-31||/d"}}}""",
        """{"range":{"uploaded_at":{"format":"strict_date","lte":"2026-12-19||/d"}}}""",
        """{"terms":{"uploaded_by":["alice"]}}""",
        """{"terms":{"file_meta":["dept=a=b"]}}""",
      ],
      clauses);
  }

  [Fact]
  public void BuildSheetSearchBody_TimeZone_SentOnTheUploadedAndCreatedRanges()
  {
    SheetSearchFilters filters = new() { CreatedFrom = new DateOnly(2024, 1, 1), UploadedTo = new DateOnly(2026, 12, 2) };
    SheetSearchRequest request = new(string.Empty, 0, 10, filters) { TimeZoneId = "Europe/Berlin" };

    JsonObject? body = OpenSearchSearchService.BuildSheetSearchBody(request, Tokens);

    JsonArray? clauses = body?["query"]?["bool"]?["filter"]?.AsArray();
    Assert.Equal("""{"range":{"file_created":{"format":"strict_date","time_zone":"Europe/Berlin","gte":"2024-01-01"}}}""", clauses?[2]?.ToJsonString());
    Assert.Equal("""{"range":{"uploaded_at":{"format":"strict_date","time_zone":"Europe/Berlin","lte":"2026-12-02||/d"}}}""", clauses?[3]?.ToJsonString());
  }

  [Theory]
  [InlineData("UTC")]
  [InlineData("Etc/UTC")]
  [InlineData("")]
  public void BuildFilters_Utc_NoTimeZone(string tz)
  {
    JsonObject clause = Assert.Single(OpenSearchSearchService.BuildFilters(new SheetSearchFilters { UploadedFrom = new DateOnly(2026, 12, 2) }, tz));

    Assert.Equal("""{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-12-02"}}}""", clause.ToJsonString());
  }

  [Fact]
  public void BuildFilters_TypesAndTags_TermsOnTheirIds()
  {
    Guid type = Guid.Parse("0198a3b4-0000-7000-8000-000000000001");
    Guid tag = Guid.Parse("0198a3b4-0000-7000-8000-000000000002");

    List<string> clauses = OpenSearchSearchService.BuildFilters(new SheetSearchFilters { DocumentTypeIds = [type], TagIds = [tag, tag] })
      .Select(f => f.ToJsonString()).ToList();

    Assert.Equal(
      [
        """{"terms":{"document_type":["0198a3b4-0000-7000-8000-000000000001"]}}""",
        """{"terms":{"tags":["0198a3b4-0000-7000-8000-000000000002"]}}""",
      ],
      clauses);
  }

  [Fact]
  public void BuildFilters_TagsAndRoutedTags_TwoTermsClausesThatMustBothMatch()
  {
    Guid tag = Guid.Parse("0198a3b4-0000-7000-8000-000000000002");
    Guid routed = Guid.Parse("0198a3b4-0000-7000-8000-000000000003");

    List<string> clauses = OpenSearchSearchService.BuildFilters(new SheetSearchFilters { TagIds = [tag], RoutedToMe = true, RoutedTagIds = [routed] })
      .Select(f => f.ToJsonString()).ToList();

    Assert.Equal(
      [
        """{"terms":{"tags":["0198a3b4-0000-7000-8000-000000000002"]}}""",
        """{"terms":{"tags":["0198a3b4-0000-7000-8000-000000000003"]}}""",
      ],
      clauses);
  }

  [Fact]
  public void BuildFilters_UntypedOnly_MatchesDocumentsWithoutAType()
  {
    JsonObject clause = Assert.Single(OpenSearchSearchService.BuildFilters(new SheetSearchFilters { IncludeUntyped = true }));

    Assert.Equal("""{"bool":{"must_not":[{"exists":{"field":"document_type"}}]}}""", clause.ToJsonString());
  }

  [Fact]
  public void BuildFilters_TypeOrUntyped_EitherMatches()
  {
    Guid type = Guid.Parse("0198a3b4-0000-7000-8000-000000000001");

    JsonObject clause = Assert.Single(OpenSearchSearchService.BuildFilters(new SheetSearchFilters { DocumentTypeIds = [type], IncludeUntyped = true }));

    Assert.Equal(
      """{"bool":{"should":[{"terms":{"document_type":["0198a3b4-0000-7000-8000-000000000001"]}},{"bool":{"must_not":[{"exists":{"field":"document_type"}}]}}],"minimum_should_match":1}}""",
      clause.ToJsonString());
  }

  // SEARCH-23
  public static TheoryData<SheetSearchExclusions, string> ExcludedClauses => new()
  {
    { new() { ContentTypes = ["application/pdf"] }, """{"terms":{"content_type":["application/pdf"]}}""" },
    { new() { AuthorNames = ["Alex Morgan"] }, """{"terms":{"file_meta":["author=Alex Morgan"]}}""" },
    { new() { UploadedBy = ["p-1"] }, """{"terms":{"uploaded_by":["p-1"]}}""" },
    { new() { DocumentTypeIds = [IdA] }, """{"terms":{"document_type":["0198a3b4-0000-7000-8000-00000000000a"]}}""" },
    { new() { Untyped = true }, """{"bool":{"must_not":[{"exists":{"field":"document_type"}}]}}""" },
    { new() { TagIds = [IdA, IdB] }, """{"terms":{"tags":["0198a3b4-0000-7000-8000-00000000000a","0198a3b4-0000-7000-8000-00000000000b"]}}""" },
    { new() { Untagged = true }, """{"bool":{"must_not":[{"exists":{"field":"tags"}}]}}""" },
    { new() { StatusIds = [IdA] }, """{"terms":{"status":["0198a3b4-0000-7000-8000-00000000000a"]}}""" },
    { new() { StatusCategories = [StatusCategory.Done] }, """{"terms":{"status":["0198a3b4-0000-7000-8000-00000000000b"]}}""" },
    { new() { StatusCategories = [StatusCategory.New] }, """{"terms":{"status":[]}}""" },
    { new() { AssignedToIds = [IdA] }, """{"terms":{"assigned_to":["0198a3b4-0000-7000-8000-00000000000a"]}}""" },
    { new() { Unassigned = true }, """{"bool":{"must_not":[{"exists":{"field":"assigned_to"}}]}}""" },
  };

  private static readonly Guid IdA = Guid.Parse("0198a3b4-0000-7000-8000-00000000000a");
  private static readonly Guid IdB = Guid.Parse("0198a3b4-0000-7000-8000-00000000000b");
  private static readonly SearchWorkContext DoneOnly = new(new DateOnly(2026, 12, 30), new Dictionary<Guid, StatusCategory> { [IdB] = StatusCategory.Done });

  [Theory]
  [MemberData(nameof(ExcludedClauses), DisableDiscoveryEnumeration = true)]
  public void BuildFilters_Excluded_NegatesTheClauseThatWouldPickIt(SheetSearchExclusions excluded, string picking)
  {
    JsonObject clause = Assert.Single(OpenSearchSearchService.BuildFilters(new SheetSearchFilters { Excluded = excluded }, "UTC", DoneOnly));

    Assert.Equal("{\"bool\":{\"must_not\":[" + picking + "]}}", clause.ToJsonString());
  }

  [Fact]
  public void BuildFilters_PickedAndExcluded_OneClauseEachPickedFirst()
  {
    IReadOnlyList<JsonObject> clauses = OpenSearchSearchService.BuildFilters(new SheetSearchFilters
    {
      DocumentTypeIds = [IdA],
      Excluded = new() { DocumentTypeIds = [IdB], ContentTypes = ["image/png", "image/tiff"] },
    });

    Assert.Equal(
      [
        """{"terms":{"document_type":["0198a3b4-0000-7000-8000-00000000000a"]}}""",
        """{"bool":{"must_not":[{"terms":{"content_type":["image/png","image/tiff"]}}]}}""",
        """{"bool":{"must_not":[{"terms":{"document_type":["0198a3b4-0000-7000-8000-00000000000b"]}}]}}""",
      ],
      clauses.Select(c => c.ToJsonString()));
  }

  [Fact]
  public void BuildFilters_AllTags_OneTermPerDistinctTag()
  {
    JsonObject clause = Assert.Single(OpenSearchSearchService.BuildFilters(new SheetSearchFilters { TagIds = [IdA, IdB, IdA], TagMode = TagMatchMode.All }));

    Assert.Equal(
      """{"bool":{"filter":[{"term":{"tags":"0198a3b4-0000-7000-8000-00000000000a"}},{"term":{"tags":"0198a3b4-0000-7000-8000-00000000000b"}}]}}""",
      clause.ToJsonString());
  }

  [Theory]
  [InlineData(TagMatchMode.Any)]
  [InlineData(TagMatchMode.All)]
  public void BuildFilters_UntaggedOnly_MatchesDocumentsWithoutTagsInEitherMode(TagMatchMode mode)
  {
    JsonObject clause = Assert.Single(OpenSearchSearchService.BuildFilters(new SheetSearchFilters { IncludeUntagged = true, TagMode = mode }));

    Assert.Equal("""{"bool":{"must_not":[{"exists":{"field":"tags"}}]}}""", clause.ToJsonString());
  }

  [Fact]
  public void BuildFilters_AnyTagOrUntagged_EitherMatches()
  {
    JsonObject clause = Assert.Single(OpenSearchSearchService.BuildFilters(new SheetSearchFilters { TagIds = [IdA], IncludeUntagged = true }));

    Assert.Equal(
      """{"bool":{"should":[{"terms":{"tags":["0198a3b4-0000-7000-8000-00000000000a"]}},{"bool":{"must_not":[{"exists":{"field":"tags"}}]}}],"minimum_should_match":1}}""",
      clause.ToJsonString());
  }

  [Fact]
  public void BuildFilters_None_ReturnsNoClauses()
  {
    Assert.Empty(OpenSearchSearchService.BuildFilters(SheetSearchFilters.None));
  }

  [Fact]
  public void BuildFilters_FromDayOnly_LeavesTheUpperSideOpen()
  {
    JsonObject range = Assert.Single(OpenSearchSearchService.BuildFilters(new SheetSearchFilters { UploadedFrom = new DateOnly(2026, 1, 2) }));

    Assert.Equal("""{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-01-02"}}}""", range.ToJsonString());
  }

  [Fact]
  public async Task SearchSheetsAsync_ErrorStatus_ThrowsHttpRequestException()
  {
    OpenSearchSearchService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.BadRequest));

    await Assert.ThrowsAsync<HttpRequestException>(() => service.SearchSheetsAsync(Request("x"), Tokens, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(-1, 10)]
  [InlineData(0, 0)]
  public async Task SearchSheetsAsync_BadPage_ThrowsArgumentOutOfRangeException(int offset, int limit)
  {
    OpenSearchSearchService service = CreateService(new RecordingHttpMessageHandler(EmptyResponse));

    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
      () => service.SearchSheetsAsync(new SheetSearchRequest("x", offset, limit, SheetSearchFilters.None), Tokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateAsync_Batch_PostsNdjsonToTheIndexBulk()
  {
    RecordingHttpMessageHandler handler = new("""{"errors":false,"items":[{"index":{"_id":"a","status":201}}]}""");

    await CreateService(handler).UpdateAsync(new SearchIndexBatch([Entry()], [], []), TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Post, method);
    Assert.Equal("http://opensearch.test/scrinium/_bulk", uri.ToString());
    Assert.Equal(2, body!.TrimEnd('\n').Split('\n').Length); // The service always sends a body.
  }

  [Fact]
  public async Task UpdateAsync_LiveAndRebuildTargets_PostsOneBulkToTheNodeNamingBothIndexes()
  {
    RecordingHttpMessageHandler handler = new("""{"errors":false,"items":[]}""");

    await CreateService(handler).UpdateAsync(new SearchIndexBatch([Entry()], [], []), new IndexTargets(true, "scrinium-20261223100000"), TestContext.Current.CancellationToken);

    (_, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal("http://opensearch.test/_bulk", uri.ToString());
    string[] lines = body!.TrimEnd('\n').Split('\n'); // The service always sends a body.
    Assert.Equal(4, lines.Length);
    List<string?> indexes = [.. new[] { lines[0], lines[2] }.Select(l => JsonNode.Parse(l)?["index"]?["_index"]?.GetValue<string>())];
    Assert.Equal(["scrinium", "scrinium-20261223100000"], indexes);
  }

  [Fact]
  public async Task UpdateAsync_TargetOnly_PostsToTheTargetsBulk()
  {
    RecordingHttpMessageHandler handler = new("""{"errors":false,"items":[]}""");

    await CreateService(handler).UpdateAsync(new SearchIndexBatch([Entry()], [], []), IndexTargets.Only("scrinium-20261223100000"), TestContext.Current.CancellationToken);

    Assert.Equal("http://opensearch.test/scrinium-20261223100000/_bulk", Assert.Single(handler.Requests).Uri.ToString());
  }

  [Fact]
  public async Task UpdateAsync_BundleDeleteWithTwoTargets_RefreshesAndDeletesInEachIndex()
  {
    RecordingHttpMessageHandler handler = new("""{"failures":[]}""");
    Identity bundle = Identity.FromGuid(Guid.NewGuid());

    await CreateService(handler).UpdateAsync(new SearchIndexBatch([], [], [bundle]), new IndexTargets(true, "scrinium-2"), TestContext.Current.CancellationToken);

    Assert.Equal(
      ["/scrinium/_refresh", "/scrinium/_delete_by_query", "/scrinium-2/_refresh", "/scrinium-2/_delete_by_query"],
      handler.Requests.Select(r => r.Uri.AbsolutePath));
  }

  [Fact]
  public async Task UpdateAsync_NoTargets_SendsNothing()
  {
    RecordingHttpMessageHandler handler = new();

    await CreateService(handler).UpdateAsync(new SearchIndexBatch([Entry()], [], []), new IndexTargets(false, null), TestContext.Current.CancellationToken);

    Assert.Empty(handler.Requests);
  }

  [Fact]
  public async Task UpdateAsync_BulkResponseWithErrors_ThrowsHttpRequestException()
  {
    RecordingHttpMessageHandler handler = new("""{"errors":true,"items":[{"index":{"_id":"a","status":400,"error":{"reason":"bad field"}}}]}""");

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(
      () => CreateService(handler).UpdateAsync(new SearchIndexBatch([Entry()], [], []), TestContext.Current.CancellationToken));

    Assert.Contains("bad field", ex.Message, StringComparison.Ordinal);
  }

  public static TheoryData<Exception> NoAnswers =>
    [new HttpRequestException("Connection refused"), new TimeoutRejectedException(), new BrokenCircuitException(), new TaskCanceledException()];

  [Theory]
  [MemberData(nameof(NoAnswers), DisableDiscoveryEnumeration = true)]
  public async Task UpdateAsync_NoAnswer_ThrowsSearchUnavailable(Exception cause)
  {
    OpenSearchSearchService service = CreateService(new ThrowingHttpMessageHandler(cause));

    SearchUnavailableException ex = await Assert.ThrowsAsync<SearchUnavailableException>(
      () => service.UpdateAsync(new SearchIndexBatch([Entry()], [], []), TestContext.Current.CancellationToken));

    Assert.Same(cause, ex.InnerException);
    Assert.False(ex.IsOverloaded);
  }

  [Theory]
  [InlineData(HttpStatusCode.RequestTimeout)]
  [InlineData(HttpStatusCode.TooManyRequests)]
  [InlineData(HttpStatusCode.BadGateway)]
  [InlineData(HttpStatusCode.ServiceUnavailable)]
  [InlineData(HttpStatusCode.GatewayTimeout)]
  public async Task UpdateAsync_StatusOfAnOutage_ThrowsSearchUnavailable(HttpStatusCode status)
  {
    SearchUnavailableException ex = await Assert.ThrowsAsync<SearchUnavailableException>(
      () => CreateService(new RecordingHttpMessageHandler(statusCode: status)).UpdateAsync(new SearchIndexBatch([Entry()], [], []), TestContext.Current.CancellationToken));

    Assert.Equal((status, status == HttpStatusCode.TooManyRequests), (ex.StatusCode, ex.IsOverloaded));
  }

  [Theory]
  [InlineData(HttpStatusCode.BadRequest)]
  [InlineData(HttpStatusCode.NotFound)]
  [InlineData(HttpStatusCode.InternalServerError)]
  public async Task UpdateAsync_AnyOtherErrorStatus_IsARefusal(HttpStatusCode status)
  {
    // ThrowsAsync wants the exact type, so this is not a SearchUnavailableException.
    await Assert.ThrowsAsync<HttpRequestException>(
      () => CreateService(new RecordingHttpMessageHandler(statusCode: status)).UpdateAsync(new SearchIndexBatch([Entry()], [], []), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateAsync_CallerCancels_ThrowsOperationCanceled()
  {
    using (CancellationTokenSource cts = new())
    {
      await cts.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(
        () => CreateService(new ThrowingHttpMessageHandler(new OperationCanceledException(cts.Token))).UpdateAsync(new SearchIndexBatch([Entry()], [], []), cts.Token));
    }
  }

  [Theory]
  [InlineData("green", HttpStatusCode.OK, true)]
  [InlineData("yellow", HttpStatusCode.OK, true)]
  [InlineData("red", HttpStatusCode.OK, false)]
  [InlineData("green", HttpStatusCode.ServiceUnavailable, false)]
  public async Task IsAvailableAsync_Answer_AsksTheTargetsHealth(string health, HttpStatusCode status, bool expected)
  {
    RecordingHttpMessageHandler handler = new(JsonSerializer.Serialize(new { status = health }), status);

    bool available = await CreateService(handler).IsAvailableAsync(new IndexTargets(true, "scrinium-2"), TestContext.Current.CancellationToken);

    Assert.Equal(expected, available);
    Assert.Equal("http://opensearch.test/_cluster/health/scrinium,scrinium-2?timeout=1s", Assert.Single(handler.Requests).Uri.ToString());
  }

  [Theory]
  [MemberData(nameof(NoAnswers), DisableDiscoveryEnumeration = true)]
  public async Task IsAvailableAsync_NoAnswer_IsFalse(Exception cause)
  {
    Assert.False(await CreateService(new ThrowingHttpMessageHandler(cause)).IsAvailableAsync(IndexTargets.LiveOnly, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateAsync_BundleDeletes_RefreshThenDeleteEachBundlesSheetsByQueryRoutedToItsShard()
  {
    RecordingHttpMessageHandler handler = new("""{"deleted":2,"failures":[]}""");
    Identity first = Identity.FromGuid(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    Identity second = Identity.FromGuid(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    await CreateService(handler).UpdateAsync(new SearchIndexBatch([], [], [first, second, first]), TestContext.Current.CancellationToken);

    Assert.Collection(
      handler.Requests,
      r => Assert.Equal("http://opensearch.test/scrinium/_refresh", r.Uri.ToString()),
      r =>
      {
        Assert.Equal(HttpMethod.Post, r.Method);
        Assert.Equal("http://opensearch.test/scrinium/_delete_by_query?routing=11111111-1111-1111-1111-111111111111&conflicts=proceed&refresh=true", r.Uri.ToString());
        Assert.Equal("""{"query":{"term":{"bundle_id":"11111111-1111-1111-1111-111111111111"}}}""", r.Body);
      },
      r => Assert.Equal("http://opensearch.test/scrinium/_delete_by_query?routing=22222222-2222-2222-2222-222222222222&conflicts=proceed&refresh=true", r.Uri.ToString()));
  }

  [Fact]
  public async Task UpdateAsync_SheetsAndBundleDelete_SendsTheBulkFirst()
  {
    RecordingHttpMessageHandler handler = new("""{"deleted":0,"failures":[]}""");
    handler.ResponseBodies.Enqueue("""{"errors":false,"items":[{"index":{"_id":"a","status":201}}]}""");

    await CreateService(handler).UpdateAsync(new SearchIndexBatch([Entry()], [], [Identity.FromGuid(Guid.NewGuid())]), TestContext.Current.CancellationToken);

    Assert.Equal(["_bulk", "_refresh", "_delete_by_query"], handler.Requests.Select(r => r.Uri.AbsolutePath.Split('/')[^1]));
  }

  [Fact]
  public async Task UpdateAsync_DeleteByQueryReportsFailures_ThrowsHttpRequestException()
  {
    RecordingHttpMessageHandler handler = new("""{"deleted":0,"failures":[{"cause":{"reason":"shard down"}}]}""");

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(
      () => CreateService(handler).UpdateAsync(new SearchIndexBatch([], [], [Identity.FromGuid(Guid.NewGuid())]), TestContext.Current.CancellationToken));

    Assert.Contains("shard down", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task UpdateAsync_EmptyBatch_SendsNothing()
  {
    RecordingHttpMessageHandler handler = new();

    await CreateService(handler).UpdateAsync(SearchIndexBatch.Empty, TestContext.Current.CancellationToken);

    Assert.Empty(handler.Requests);
  }

  [Fact]
  public void Constructor_BlankIndexName_ThrowsArgumentException()
  {
    using (TestMeterFactory meters = new())
    using (SearchActivity activity = new(TimeProvider.System, meters))
    {
      Assert.Throws<ArgumentException>(() => new OpenSearchSearchService(new HttpClient(), " ", activity, TimeProvider.System));
    }
  }

  [Fact]
  public void Constructor_NullArgument_ThrowsArgumentNullException()
  {
    using (HttpClient client = new())
    using (TestMeterFactory meters = new())
    using (SearchActivity activity = new(TimeProvider.System, meters))
    {
      // null! deliberately violates the contract to test the guard clauses.
      Assert.Throws<ArgumentNullException>(() => new OpenSearchSearchService(null!, "scrinium", activity, TimeProvider.System));
      Assert.Throws<ArgumentNullException>(() => new OpenSearchSearchService(client, "scrinium", null!, TimeProvider.System));
      Assert.Throws<ArgumentNullException>(() => new OpenSearchSearchService(client, "scrinium", activity, null!));
    }
  }

  [Fact]
  public async Task SearchSheetsAsync_TwoRequests_AreRecordedAsOneSearchWithTheTimesAddedUp()
  {
    Guid id = Guid.NewGuid();
    string json = $$$$"""{"took":12,"hits":{"total":{"value":1},"hits":[{"_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{id}}}}","position":1}}]}}""";

    (SearchGroupTotals searches, _) = await RecordAsync(
      () => new HttpResponseMessage { Content = new StringContent(json) },
      service => CallAsync(service, SearchCallKind.Search, Tokens, TestContext.Current.CancellationToken));

    Assert.Equal(new SearchGroupTotals(SearchLayerTotals.Zero, new SearchLayerTotals(1, 0, 60), 24), searches);
  }

  // ADMIN-4: what each call records in SearchActivity.
  [Theory]
  [InlineData(SearchCallKind.Search)]
  [InlineData(SearchCallKind.Similar)]
  [InlineData(SearchCallKind.Facets)]
  public async Task SearchCall_Answer_RecordsTheRoundTripAndTook(SearchCallKind kind)
  {
    (SearchGroupTotals searches, SearchGroupTotals filterCounts) = await RecordAsync(
      () => new HttpResponseMessage { Content = new StringContent("""{"took":12,"hits":{"hits":[]}}""") },
      service => CallAsync(service, kind, Tokens, TestContext.Current.CancellationToken));

    SearchGroupTotals expected = new(SearchLayerTotals.Zero, new SearchLayerTotals(1, 0, 30), 12);
    Assert.Equal(kind == SearchCallKind.Facets ? (SearchGroupTotals.Zero, expected) : (expected, SearchGroupTotals.Zero), (searches, filterCounts));
  }

  [Theory]
  [InlineData(SearchCallKind.Search)]
  [InlineData(SearchCallKind.Similar)]
  [InlineData(SearchCallKind.Facets)]
  public async Task SearchCall_ErrorStatusNetworkFailureOrBadJson_RecordsAFailureAndThrows(SearchCallKind kind)
  {
    Task Failing<TException>(OpenSearchSearchService service)
      where TException : Exception =>
      Assert.ThrowsAnyAsync<TException>(() => CallAsync(service, kind, Tokens, TestContext.Current.CancellationToken));

    (SearchGroupTotals, SearchGroupTotals)[] recorded =
    [
      await RecordAsync(() => new HttpResponseMessage(HttpStatusCode.InternalServerError), Failing<HttpRequestException>),
      await RecordAsync(() => throw new HttpRequestException("refused"), Failing<HttpRequestException>),
      await RecordAsync(() => new HttpResponseMessage { Content = new StringContent("not json") }, Failing<JsonException>),
    ];

    SearchGroupTotals expected = new(SearchLayerTotals.Zero, new SearchLayerTotals(0, 1, 0), 0);
    Assert.All(recorded, r => Assert.Equal(kind == SearchCallKind.Facets ? (SearchGroupTotals.Zero, expected) : (expected, SearchGroupTotals.Zero), r));
  }

  [Fact]
  public async Task SearchSheetsAsync_Cancelled_RecordsNothing()
  {
    using (CancellationTokenSource cancelled = new())
    {
      (SearchGroupTotals searches, _) = await RecordAsync(
        () =>
        {
          cancelled.Cancel();
          throw new TaskCanceledException();
        },
        service => Assert.ThrowsAnyAsync<OperationCanceledException>(() => CallAsync(service, SearchCallKind.Search, Tokens, cancelled.Token)));

      Assert.Equal(SearchGroupTotals.Zero, searches);
    }
  }

  [Theory]
  [InlineData(SearchCallKind.Search)]
  [InlineData(SearchCallKind.Similar)]
  [InlineData(SearchCallKind.Facets)]
  public async Task SearchCall_NoUsableToken_SendsAndRecordsNothing(SearchCallKind kind)
  {
    (SearchGroupTotals, SearchGroupTotals) recorded = await RecordAsync(
      () => throw new InvalidOperationException("Nothing may be sent."),
      service => CallAsync(service, kind, [" "], TestContext.Current.CancellationToken));

    Assert.Equal((SearchGroupTotals.Zero, SearchGroupTotals.Zero), recorded);
  }

  [Fact]
  public async Task UpdateAsync_Batch_RecordsNothing()
  {
    (SearchGroupTotals, SearchGroupTotals) recorded = await RecordAsync(
      () => new HttpResponseMessage { Content = new StringContent("""{"errors":false,"items":[]}""") },
      service => service.UpdateAsync(new SearchIndexBatch([Entry()], [], []), TestContext.Current.CancellationToken));

    Assert.Equal((SearchGroupTotals.Zero, SearchGroupTotals.Zero), recorded);
  }

  // UI-47: with words, a second request finds the pages; the caller waited for both.
  [Theory]
  [InlineData(true, 30)]
  [InlineData(false, 60)]
  public async Task SearchSheetsAsync_Answered_ReturnsTheRoundTripOverItsRequests(bool withinOnePage, int expectedMs)
  {
    Guid id = Guid.NewGuid();
    string json = $$$$"""{"took":5,"hits":{"total":{"value":1,"relation":"eq"},"hits":[{"_source":{"sheet_id":"{{{{id}}}}","bundle_id":"{{{{id}}}}","position":1}}]},"aggregations":{"bundles":{"value":1}}}""";
    SheetSearchResult? result = null;

    await RecordAsync(
      () => new HttpResponseMessage { Content = new StringContent(json) },
      async service => result = await service.SearchSheetsAsync(Request("x") with { WithinOnePage = withinOnePage, MatchingPages = 3 }, ["user_1"], TestContext.Current.CancellationToken));

    Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), result?.RoundTrip);
  }

  [Fact]
  public async Task SearchSheetsAsync_NoTokens_HasNoRoundTrip()
  {
    SheetSearchResult result = await CreateService(new RecordingHttpMessageHandler("{}")).SearchSheetsAsync(Request("x"), [], TestContext.Current.CancellationToken);

    Assert.Null(result.RoundTrip);
  }

  private static Task CallAsync(OpenSearchSearchService service, SearchCallKind kind, string[] tokens, CancellationToken ct) => kind switch
  {
    SearchCallKind.Search => service.SearchSheetsAsync(Request("x"), tokens, ct),
    SearchCallKind.Similar => service.FindSimilarAsync(new SimilarSearchRequest(Identity.FromGuid(Guid.NewGuid()), [Identity.FromGuid(Guid.NewGuid())], 10), tokens, ct),
    _ => service.GetFacetsAsync(new SheetFacetRequest("x", SheetSearchFilters.None, "UTC", UploadHistogramSpan.For(null, null, new DateOnly(2026, 12, 24)), 10, 10, null), tokens, ct),
  };

  // Runs one call against a node that takes 30 ms to give this answer; returns what was recorded.
  private static async Task<(SearchGroupTotals Searches, SearchGroupTotals FilterCounts)> RecordAsync(Func<HttpResponseMessage> answer, Func<OpenSearchSearchService, Task> call)
  {
    FakeTimeProvider time = new(UploadedAt);
    using (TestMeterFactory meters = new())
    using (SearchActivity activity = new(time, meters))
    using (HttpClient client = new(new SlowHandler(time, TimeSpan.FromMilliseconds(30), answer)) { BaseAddress = Node })
    {
      await call(new OpenSearchSearchService(client, "scrinium", activity, time));
      time.Advance(SearchActivity.BucketLength);
      SearchActivityBucket bucket = activity.Read().Buckets[^1];
      return (bucket.Searches, bucket.FilterCounts);
    }
  }

  private sealed class SlowHandler(FakeTimeProvider time, TimeSpan takes, Func<HttpResponseMessage> answer) : HttpMessageHandler
  {
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      time.Advance(takes);
      return Task.FromResult(answer());
    }
  }

  private static SheetIndexEntry Entry()
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, TestPrincipals.Alice);
    SourceFile file = SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "a.pdf", "application/pdf", 1, new string('a', 64), 1);
    return new SheetIndexEntry(sheet, 3, file, [], ["user_1"]);
  }

  private static OpenSearchSearchService CreateService(HttpMessageHandler handler) =>
    TestSearchService.Create(new HttpClient(handler) { BaseAddress = Node }, "scrinium");

  private static SheetSearchRequest Request(string query) => new(query, 0, 20, SheetSearchFilters.None);
}