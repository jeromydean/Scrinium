using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchFacetsQueryTests
{
  private static readonly string[] Tokens = ["user_1"];
  private static readonly Guid TypeA = Guid.Parse("0193f000-0000-7000-8000-00000000000a");
  private static readonly Guid TagA = Guid.Parse("0193f000-0000-7000-8000-0000000000a1");
  private static readonly Guid Routed = Guid.Parse("0193f000-0000-7000-8000-0000000000b1");
  private const string Words = "invoice";
  private static readonly UploadHistogramSpan Span = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 30), HistogramInterval.Day);

  // Every facet's filter: one clause per facet, plus the file name (not a facet).
  private static readonly SheetSearchFilters AllFilters = new()
  {
    ContentTypes = ["application/pdf"],
    FileName = "invoice",
    UploadedFrom = new DateOnly(2026, 12, 1),
    UploadedTo = new DateOnly(2026, 12, 30),
    UploadedBy = ["p-1"],
    AuthorNames = ["Alex Morgan"],
    DocumentTypeIds = [TypeA],
    IncludeUntyped = true,
    TagIds = [TagA],
    RoutedToMe = true,
    RoutedTagIds = [Routed],
  };

  private static SheetFacetRequest Request(SheetSearchFilters? filters = null, string query = "", string tz = "UTC", string? caller = null, int tagLimit = 10, int uploaderLimit = 10, Guid[]? routedCount = null) =>
    new(query, filters ?? SheetSearchFilters.None, tz, Span, tagLimit, uploaderLimit, caller) { RoutedCountTagIds = routedCount ?? [] };

  private static JsonObject Build(SheetFacetRequest request) =>
    OpenSearchFacetsQuery.Build(request, Tokens) ?? throw new InvalidOperationException("No body.");

  // The JSON of the clauses in a facet's filter (match_all reads as none).
  private static List<string> FilterClauses(JsonObject body, string facet)
  {
    JsonNode? filter = body["aggs"]?[facet]?["filter"];
    if (filter?["match_all"] is not null)
    {
      return [];
    }

    return filter?["bool"]?["filter"]?.AsArray().Select(c => c?.ToJsonString() ?? string.Empty).ToList() ?? [];
  }

  // The JSON of the main query's filters after the access and entry kind filters: those every facet shares.
  private static List<string> SharedClauses(JsonObject body) =>
    body["query"]?["bool"]?["filter"]?.AsArray().Skip(2).Select(c => c?.ToJsonString() ?? string.Empty).ToList() ?? [];

  private static bool HasField(List<string> clauses, string fragment) => clauses.Any(c => c.Contains(fragment, StringComparison.Ordinal));

  [Fact]
  public void Build_NoTokens_ReturnsNull()
  {
    Assert.Null(OpenSearchFacetsQuery.Build(Request(), []));
  }

  [Fact]
  public void Build_Body_SizeZeroWithTheMainQueryAndTheAccessEntryKindAndSharedFiltersOnly()
  {
    JsonObject body = Build(Request(AllFilters, query: "invoice"));

    Assert.Equal(0, body["size"]?.GetValue<int>());
    Assert.False(body["track_total_hits"]?.GetValue<bool>());
    Assert.NotNull(body["query"]?["bool"]?["must"]?["simple_query_string"]);
    Assert.Equal("""[{"terms":{"access_tokens":["user_1"]}},{"term":{"entry_kind":"bundle"}},{"match":{"file_name":{"query":"invoice","operator":"and"}}}]""", body["query"]?["bool"]?["filter"]?.ToJsonString());
    Assert.Null(body["collapse"]);
  }

  [Theory]
  [InlineData(OpenSearchFacetsQuery.DocumentTypesAggregation, "document_type")]
  [InlineData(OpenSearchFacetsQuery.FileTypesAggregation, "content_type")]
  [InlineData(OpenSearchFacetsQuery.FileTypeGroupsAggregation, "content_type")]
  [InlineData(OpenSearchFacetsQuery.AuthorsAggregation, "author=")]
  [InlineData(OpenSearchFacetsQuery.UploadersAggregation, "uploaded_by")]
  [InlineData(OpenSearchFacetsQuery.TagsAggregation, "0000000000a1")]
  [InlineData(OpenSearchFacetsQuery.RoutedToMeAggregation, "0000000000b1\"]}}")]
  public void Build_EachFacet_LeavesOutOnlyItsOwnFilter(string facet, string ownFragment)
  {
    JsonObject body = Build(Request(AllFilters, routedCount: [Routed]));
    int allClauses = OpenSearchSearchService.BuildFilters(AllFilters).Count;

    List<string> clauses = FilterClauses(body, facet);

    // The routed count adds its own tags clause after the other filters. The file name isn't a facet, so the main query has it.
    int expected = facet == OpenSearchFacetsQuery.RoutedToMeAggregation ? allClauses : allClauses - 1;
    Assert.Equal(expected, clauses.Count + SharedClauses(body).Count);
    Assert.Equal(facet == OpenSearchFacetsQuery.RoutedToMeAggregation ? 1 : 0, clauses.Count(c => c.Contains(ownFragment, StringComparison.Ordinal)));
    Assert.True(HasField(SharedClauses(body), "file_name"));
    Assert.False(HasField(clauses, "file_name"));
  }

  [Fact]
  public void Build_TagFacet_LeavesOutTagsButKeepsRoutedTags()
  {
    JsonObject body = Build(Request(AllFilters));

    List<string> clauses = FilterClauses(body, OpenSearchFacetsQuery.TagsAggregation);

    Assert.False(HasField(clauses, TagA.ToString()));
    Assert.True(HasField(clauses, Routed.ToString()));
    Assert.True(HasField(clauses, "document_type"));
  }

  [Fact]
  public void Build_UploadedFacet_ReplacesTheUploadedFilterWithTheHistogramSpan()
  {
    SheetSearchFilters filters = new() { UploadedFrom = new DateOnly(2026, 1, 1), UploadedTo = new DateOnly(2026, 1, 5), FileName = "x" };

    JsonObject body = Build(Request(filters));
    List<string> clauses = FilterClauses(body, OpenSearchFacetsQuery.UploadedAggregation);

    Assert.Equal(["""{"match":{"file_name":{"query":"x","operator":"and"}}}"""], SharedClauses(body));
    Assert.Equal(
      [
        """{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-12-01","lte":"2026-12-30||/d"}}}""",
      ],
      clauses);
  }

  [Fact]
  public void Build_NoFiltersWithWords_EveryFacetMatchesAll()
  {
    JsonObject body = Build(Request(query: Words));

    Assert.Equal("""{"match_all":{}}""", body["aggs"]?[OpenSearchFacetsQuery.DocumentTypesAggregation]?["filter"]?.ToJsonString());
    Assert.Equal("""{"match_all":{}}""", body["aggs"]?[OpenSearchFacetsQuery.TagsAggregation]?["filter"]?.ToJsonString());
  }

  [Fact]
  public void Build_DocumentTypesWithWords_AllTypesAndNoTypeAsMissing()
  {
    JsonNode? aggs = Build(Request(query: Words))["aggs"]?[OpenSearchFacetsQuery.DocumentTypesAggregation]?["aggs"];

    Assert.Equal("""{"field":"document_type","size":200}""", aggs?["values"]?["terms"]?.ToJsonString());
    Assert.Equal("""{"field":"document_type"}""", aggs?["none"]?["missing"]?.ToJsonString());
  }

  [Fact]
  public void Build_IncludeUntyped_LeftOutOnlyOfTheTypeFacet()
  {
    JsonObject body = Build(Request(new SheetSearchFilters { IncludeUntyped = true }, query: Words));

    Assert.Empty(FilterClauses(body, OpenSearchFacetsQuery.DocumentTypesAggregation));
    Assert.True(HasField(FilterClauses(body, OpenSearchFacetsQuery.FileTypesAggregation), "\"exists\":{\"field\":\"document_type\"}"));
  }

  [Fact]
  public void Build_FileTypes_TermsOnContentTypeSize50()
  {
    JsonNode? terms = Build(Request())["aggs"]?[OpenSearchFacetsQuery.FileTypesAggregation]?["aggs"]?["values"]?["terms"];

    Assert.Equal("""{"field":"content_type","size":50}""", terms?.ToJsonString());
  }

  [Fact]
  public void Build_RoutedToMe_OnlyWithRoutedTags()
  {
    Assert.Null(Build(Request())["aggs"]?[OpenSearchFacetsQuery.RoutedToMeAggregation]);

    JsonObject body = Build(Request(new SheetSearchFilters { TagIds = [TagA] }, query: Words, routedCount: [Routed]));
    List<string> clauses = FilterClauses(body, OpenSearchFacetsQuery.RoutedToMeAggregation);

    Assert.Equal(["{\"terms\":{\"tags\":[\"" + TagA + "\"]}}", "{\"terms\":{\"tags\":[\"" + Routed + "\"]}}"], clauses);
    Assert.Null(body["aggs"]?[OpenSearchFacetsQuery.RoutedToMeAggregation]?["aggs"]);
  }

  [Fact]
  public void Build_RoutedToMeOn_ItsFilterLeftOutOfItsOwnCount()
  {
    JsonObject body = Build(Request(new SheetSearchFilters { RoutedToMe = true, RoutedTagIds = [Routed] }, query: Words, routedCount: [Routed]));

    List<string> clauses = FilterClauses(body, OpenSearchFacetsQuery.RoutedToMeAggregation);

    Assert.Equal(["{\"terms\":{\"tags\":[\"" + Routed + "\"]}}"], clauses);
  }

  // SEARCH-23
  [Fact]
  public void Build_Excluded_OnceInTheMainQueryAndInNoFacet()
  {
    Guid excluded = Guid.Parse("0193f000-0000-7000-8000-0000000000e1");
    SheetSearchFilters filters = AllFilters with { Excluded = new() { TagIds = [excluded], ContentTypes = ["image/png"] } };

    JsonObject body = Build(Request(filters, routedCount: [Routed]));

    Assert.Equal(
      [
        """{"match":{"file_name":{"query":"invoice","operator":"and"}}}""",
        """{"bool":{"must_not":[{"terms":{"content_type":["image/png"]}}]}}""",
        """{"bool":{"must_not":[{"terms":{"tags":["0193f000-0000-7000-8000-0000000000e1"]}}]}}""",
      ],
      SharedClauses(body));
    foreach (KeyValuePair<string, JsonNode?> facet in body["aggs"]?.AsObject() ?? [])
    {
      List<string> clauses = FilterClauses(body, facet.Key);
      Assert.False(HasField(clauses, excluded.ToString()), facet.Key);
      Assert.False(HasField(clauses, "file_name"), facet.Key);
    }
  }

  [Fact]
  public void Build_AllTags_NarrowTheirOwnFacetButNotUntagged()
  {
    JsonObject body = Build(Request(new SheetSearchFilters { TagIds = [TagA], TagMode = TagMatchMode.All, ContentTypes = ["application/pdf"] }));

    string required = "{\"bool\":{\"filter\":[{\"term\":{\"tags\":\"" + TagA + "\"}}]}}";
    Assert.Contains(required, FilterClauses(body, OpenSearchFacetsQuery.TagsAggregation));
    Assert.Contains(required, FilterClauses(body, OpenSearchFacetsQuery.FileTypesAggregation));
    Assert.Equal(
      ["""{"terms":{"content_type":["application/pdf"]}}""", """{"bool":{"must_not":[{"exists":{"field":"tags"}}]}}"""],
      FilterClauses(body, OpenSearchFacetsQuery.UntaggedAggregation));
  }

  [Fact]
  public void Build_AnyTagsOrUntagged_LeftOutOfTheTagsAndUntaggedCounts()
  {
    JsonObject body = Build(Request(new SheetSearchFilters { TagIds = [TagA], IncludeUntagged = true }));

    Assert.Empty(FilterClauses(body, OpenSearchFacetsQuery.TagsAggregation));
    Assert.Equal(["""{"bool":{"must_not":[{"exists":{"field":"tags"}}]}}"""], FilterClauses(body, OpenSearchFacetsQuery.UntaggedAggregation));
    Assert.True(HasField(FilterClauses(body, OpenSearchFacetsQuery.FileTypesAggregation), TagA.ToString()));
  }

  [Fact]
  public void Parse_Untagged_IsTheAggregationsCount()
  {
    Assert.Equal(6, OpenSearchFacetsQuery.Parse("""{"took":1,"aggregations":{"untagged":{"doc_count":6}}}""", HistogramInterval.Day).Untagged);
    Assert.Equal(0, OpenSearchFacetsQuery.Parse("""{"took":1}""", HistogramInterval.Day).Untagged);
  }

  [Fact]
  public void Build_TagsWithWords_TopNWithTheLimit()
  {
    JsonNode? top = Build(Request(query: Words, tagLimit: 7))["aggs"]?[OpenSearchFacetsQuery.TagsAggregation]?["aggs"]?["top"];

    Assert.Equal("""{"field":"tags","size":7}""", top?["terms"]?.ToJsonString());
    Assert.Null(Build(Request())["aggs"]?[OpenSearchFacetsQuery.TagsAggregation]?["aggs"]?["selected"]);
  }

  [Fact]
  public void Build_SelectedTags_IncludeAggregationForThem()
  {
    JsonNode? selected = Build(Request(new SheetSearchFilters { TagIds = [TagA] }))["aggs"]?[OpenSearchFacetsQuery.TagsAggregation]?["aggs"]?["selected"];

    Assert.Equal("{\"field\":\"tags\",\"size\":1,\"include\":[\"" + TagA + "\"]}", selected?["terms"]?.ToJsonString());
  }

  [Fact]
  public void Build_Uploaders_SelectedAndCallerIncluded()
  {
    JsonNode? aggs = Build(Request(new SheetSearchFilters { UploadedBy = ["p-1", "p-2"] }, caller: "p-me", uploaderLimit: 3))["aggs"]?[OpenSearchFacetsQuery.UploadersAggregation]?["aggs"];

    Assert.Equal(3, aggs?["top"]?["terms"]?["size"]?.GetValue<int>());
    Assert.Equal("""{"field":"uploaded_by","size":3,"include":["p-1","p-2","p-me"]}""", aggs?["selected"]?["terms"]?.ToJsonString());
  }

  [Fact]
  public void Build_Authors_TopPairsOfTheAuthorKeyAndTheSelectedNames()
  {
    JsonNode? aggs = Build(Request(new SheetSearchFilters { AuthorNames = ["Alex Morgan", " ", "O'Neil (Ops)"] }) with { AuthorLimit = 4 })["aggs"]?[OpenSearchFacetsQuery.AuthorsAggregation]?["aggs"];

    Assert.Equal("""{"field":"file_meta","size":4,"include":"author=.*"}""", aggs?["top"]?["terms"]?.ToJsonString());
    Assert.Equal(["author=Alex Morgan", "author=O'Neil (Ops)"], aggs?["selected"]?["terms"]?["include"]?.AsArray().Select(v => v?.GetValue<string>()) ?? []);
  }

  [Fact]
  public void Build_AuthorNames_FilterTheOtherFacetsByTheExactPairs()
  {
    JsonObject body = Build(Request(new SheetSearchFilters { AuthorNames = ["Alex Morgan", "Jo Lee"] }));

    Assert.Equal(["""{"terms":{"file_meta":["author=Alex Morgan","author=Jo Lee"]}}"""], FilterClauses(body, OpenSearchFacetsQuery.TagsAggregation));
  }

  [Fact]
  public void Build_FileTypeGroups_OneNamedFilterPerGroup()
  {
    JsonObject? groups = Build(Request())["aggs"]?[OpenSearchFacetsQuery.FileTypeGroupsAggregation]?["aggs"]?["values"]?["filters"]?["filters"]?.AsObject();

    Assert.Equal(["pdf", "word", "excel", "powerpoint", "images"], groups?.Select(g => g.Key) ?? []);
    Assert.Equal("""{"terms":{"content_type":["image/jpeg","image/png","image/tiff"]}}""", groups?["images"]?.ToJsonString());
  }

  [Fact]
  public void Build_CallerAlsoSelected_IncludedOnce()
  {
    JsonNode? selected = Build(Request(new SheetSearchFilters { UploadedBy = ["p-me"] }, caller: "p-me"))["aggs"]?[OpenSearchFacetsQuery.UploadersAggregation]?["aggs"]?["selected"];

    Assert.Equal("""["p-me"]""", selected?["terms"]?["include"]?.ToJsonString());
  }

  [Theory]
  [InlineData(HistogramInterval.Day, "day")]
  [InlineData(HistogramInterval.Week, "week")]
  [InlineData(HistogramInterval.Month, "month")]
  public void Build_Histogram_IntervalTimeZoneAndBounds(HistogramInterval interval, string expected)
  {
    SheetFacetRequest request = Request(tz: "Europe/Berlin") with { Histogram = Span with { Interval = interval } };

    JsonNode? histogram = Build(request)["aggs"]?[OpenSearchFacetsQuery.UploadedAggregation]?["aggs"]?["histogram"];

    Assert.Equal(
      "{\"field\":\"uploaded_at\",\"calendar_interval\":\"" + expected + "\",\"format\":\"yyyy-MM-dd\",\"min_doc_count\":0,"
        + "\"extended_bounds\":{\"min\":\"2026-12-01\",\"max\":\"2026-12-30\"},"
        + "\"hard_bounds\":{\"min\":\"2026-12-01\",\"max\":\"2026-12-31\"},\"time_zone\":\"Europe/Berlin\"}",
      histogram?["date_histogram"]?.ToJsonString());
    Assert.Contains("\"time_zone\":\"Europe/Berlin\"", FilterClauses(Build(request), OpenSearchFacetsQuery.UploadedAggregation)[0], StringComparison.Ordinal);
  }

  [Fact]
  public void Build_HistogramInUtc_NoTimeZone()
  {
    JsonNode? histogram = Build(Request())["aggs"]?[OpenSearchFacetsQuery.UploadedAggregation]?["aggs"]?["histogram"]?["date_histogram"];

    Assert.Null(histogram?["time_zone"]);
  }

  [Theory]
  [InlineData("")]
  [InlineData(Words)]
  public void Build_AnyQuery_CountsEntriesWithoutCardinality(string query)
  {
    string json = Build(Request(AllFilters, query: query, routedCount: [Routed])).ToJsonString();

    Assert.DoesNotContain("cardinality", json, StringComparison.Ordinal);
    Assert.DoesNotContain("\"sheet\"", json, StringComparison.Ordinal);
  }

  [Fact]
  public void Build_Words_SearchesTheBundleTextInsteadOfThePageText()
  {
    string? fields = Build(Request(query: Words))["query"]?["bool"]?["must"]?["simple_query_string"]?["fields"]?.ToJsonString();

    Assert.Contains("\"bundle_text\"", fields, StringComparison.Ordinal);
    Assert.DoesNotContain("page_text", fields, StringComparison.Ordinal);
  }

  [Fact]
  public void Build_SpanEndingOnTheLastDay_LeavesTheHardUpperBoundOut()
  {
    SheetFacetRequest request = Request() with { Histogram = new UploadHistogramSpan(new DateOnly(9999, 12, 1), DateOnly.MaxValue, HistogramInterval.Day) };

    JsonNode? histogram = Build(request)["aggs"]?[OpenSearchFacetsQuery.UploadedAggregation]?["aggs"]?["histogram"]?["date_histogram"];

    Assert.Equal("""{"min":"9999-12-01"}""", histogram?["hard_bounds"]?.ToJsonString());
  }

  [Theory]
  [InlineData(0, 10)]
  [InlineData(10, 0)]
  public void Build_LimitBelowOne_ThrowsArgumentOutOfRangeException(int tagLimit, int uploaderLimit)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchFacetsQuery.Build(Request(tagLimit: tagLimit, uploaderLimit: uploaderLimit), Tokens));
  }

  [Fact]
  public void Build_AuthorLimitBelowOne_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchFacetsQuery.Build(Request() with { AuthorLimit = 0 }, Tokens));
  }

  [Fact]
  public void Parse_Response_ReadsEveryFacetAndMergesTopAndSelected()
  {
    const string json = """
      {"took":17,"aggregations":{
        "document_types":{"doc_count":9,"values":{"buckets":[{"key":"t1","doc_count":3}]},"none":{"doc_count":2}},
        "file_types":{"doc_count":9,"values":{"buckets":[{"key":"application/pdf","doc_count":5}]}},
        "file_type_groups":{"doc_count":9,"values":{"buckets":{"pdf":{"doc_count":5},"word":{"doc_count":0}}}},
        "authors":{"doc_count":9,"top":{"buckets":[{"key":"author=Alex Morgan","doc_count":3}]},
                   "selected":{"buckets":[{"key":"author=Alex Morgan","doc_count":3},{"key":"author=a=b","doc_count":1}]}},
        "tags":{"doc_count":9,"top":{"buckets":[{"key":"g1","doc_count":4},{"key":"g2","doc_count":1}]},
                "selected":{"buckets":[{"key":"g2","doc_count":1},{"key":"g9","doc_count":1}]}},
        "uploaders":{"doc_count":9,"top":{"buckets":[{"key":"p1","doc_count":5}]},"selected":{"buckets":[]}},
        "routed_to_me":{"doc_count":2},
        "uploaded":{"doc_count":9,"histogram":{"buckets":[{"key_as_string":"2026-12-01","key":1,"doc_count":0},{"key_as_string":"2026-12-02","key":2,"doc_count":5}]}}
      }}
      """;

    SheetFacetResult result = OpenSearchFacetsQuery.Parse(json, HistogramInterval.Day);

    Assert.Equal([new FacetCount("t1", 3), new FacetCount(null, 2)], result.DocumentTypes);
    Assert.Equal([new FacetCount("application/pdf", 5)], result.FileTypes);
    Assert.Equal([new FacetCount("g1", 4), new FacetCount("g2", 1), new FacetCount("g9", 1)], result.Tags);
    Assert.Equal([new FacetCount("p1", 5)], result.Uploaders);
    Assert.Equal([new FacetCount("pdf", 5), new FacetCount("word", 0)], result.FileTypeGroups);
    Assert.Equal([new FacetCount("Alex Morgan", 3), new FacetCount("a=b", 1)], result.Authors);
    Assert.Equal(2, result.RoutedToMe);
    Assert.Equal(HistogramInterval.Day, result.Uploaded.Interval);
    Assert.Equal([new HistogramBucket(new DateOnly(2026, 12, 1), 0), new HistogramBucket(new DateOnly(2026, 12, 2), 5)], result.Uploaded.Buckets);
    Assert.Equal(17, result.TookMs);
  }

  [Fact]
  public void Parse_SelectedValueWithNoMatches_IsMissingFromTheBuckets()
  {
    // OpenSearch leaves an included value with no matches out; the client shows it with 0.
    const string json = """{"took":1,"aggregations":{"tags":{"doc_count":0,"top":{"buckets":[]},"selected":{"buckets":[]}}}}""";

    Assert.Empty(OpenSearchFacetsQuery.Parse(json, HistogramInterval.Week).Tags);
  }

  [Fact]
  public void Parse_NoAggregations_EmptyCountsAndNoRoutedCount()
  {
    SheetFacetResult result = OpenSearchFacetsQuery.Parse("""{"took":3}""", HistogramInterval.Month);

    Assert.Empty(result.DocumentTypes);
    Assert.Empty(result.FileTypes);
    Assert.Empty(result.Tags);
    Assert.Empty(result.Uploaders);
    Assert.Null(result.RoutedToMe);
    Assert.Equal(new UploadHistogram(HistogramInterval.Month, []), result.Uploaded with { Buckets = [] });
    Assert.Empty(result.Uploaded.Buckets);
    Assert.Equal(3, result.TookMs);
  }

  [Fact]
  public async Task GetFacetsAsync_NoTokens_EmptyWithoutCallingTheIndex()
  {
    RecordingHttpMessageHandler handler = new("{}");
    using (HttpClient client = new(handler) { BaseAddress = new Uri("http://opensearch.test/") })
    {
      OpenSearchSearchService service = TestSearchService.Create(client, "scrinium");

      SheetFacetResult result = await service.GetFacetsAsync(Request(), [], TestContext.Current.CancellationToken);

      Assert.Empty(result.DocumentTypes);
      Assert.Null(result.RoutedToMe);
      Assert.Empty(handler.Requests);
    }
  }

  [Fact]
  public async Task GetFacetsAsync_Tokens_PostsTheBodyToSearchAndReadsIt()
  {
    RecordingHttpMessageHandler handler = new("""{"took":4,"aggregations":{"file_types":{"values":{"buckets":[{"key":"image/png","doc_count":2}]}}}}""");
    using (HttpClient client = new(handler) { BaseAddress = new Uri("http://opensearch.test/") })
    {
      OpenSearchSearchService service = TestSearchService.Create(client, "scrinium");

      SheetFacetResult result = await service.GetFacetsAsync(Request(), Tokens, TestContext.Current.CancellationToken);

      Assert.Equal([new FacetCount("image/png", 2)], result.FileTypes);
      Assert.Equal(4, result.TookMs);
      Assert.Equal("http://opensearch.test/scrinium/_search", Assert.Single(handler.Requests).Uri.ToString());
    }
  }
}