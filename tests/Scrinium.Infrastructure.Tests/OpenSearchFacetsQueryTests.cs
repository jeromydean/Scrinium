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
  // Words in q: every facet counts bundles with cardinality (a blank q with bundle-level filters counts anchor sheets instead).
  private const string Words = "invoice";
  private const string AnchorTerm = """{"term":{"bundle_anchor":true}}""";
  private static readonly string[] AnchorFacets = [OpenSearchFacetsQuery.DocumentTypesAggregation, OpenSearchFacetsQuery.TagsAggregation, OpenSearchFacetsQuery.RoutedToMeAggregation];
  private static readonly string[] BundleFacets = [OpenSearchFacetsQuery.FileTypesAggregation, OpenSearchFacetsQuery.UploadersAggregation, OpenSearchFacetsQuery.UploadedAggregation];
  private static readonly UploadHistogramSpan Span = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 30), HistogramInterval.Day);

  // Every facet's filter: one clause per facet, plus the file name (not a facet).
  private static readonly SheetSearchFilters AllFilters = new()
  {
    ContentTypes = ["application/pdf"],
    FileName = "invoice",
    UploadedFrom = new DateOnly(2026, 12, 1),
    UploadedTo = new DateOnly(2026, 12, 30),
    UploadedBy = ["p-1"],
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

  private static bool HasField(List<string> clauses, string fragment) => clauses.Any(c => c.Contains(fragment, StringComparison.Ordinal));

  [Fact]
  public void Build_NoTokens_ReturnsNull()
  {
    Assert.Null(OpenSearchFacetsQuery.Build(Request(), []));
  }

  [Fact]
  public void Build_Body_SizeZeroWithTheMainQueryAndAccessFilterOnly()
  {
    JsonObject body = Build(Request(AllFilters, query: "invoice"));

    Assert.Equal(0, body["size"]?.GetValue<int>());
    Assert.False(body["track_total_hits"]?.GetValue<bool>());
    Assert.NotNull(body["query"]?["bool"]?["must"]?["simple_query_string"]);
    Assert.Equal("""[{"terms":{"access_tokens":["user_1"]}}]""", body["query"]?["bool"]?["filter"]?.ToJsonString());
    Assert.Null(body["collapse"]);
  }

  [Theory]
  [InlineData(OpenSearchFacetsQuery.DocumentTypesAggregation, "document_type")]
  [InlineData(OpenSearchFacetsQuery.FileTypesAggregation, "content_type")]
  [InlineData(OpenSearchFacetsQuery.UploadersAggregation, "uploaded_by")]
  [InlineData(OpenSearchFacetsQuery.TagsAggregation, "0000000000a1")]
  [InlineData(OpenSearchFacetsQuery.RoutedToMeAggregation, "0000000000b1\"]}}")]
  public void Build_EachFacet_LeavesOutOnlyItsOwnFilter(string facet, string ownFragment)
  {
    JsonObject body = Build(Request(AllFilters, routedCount: [Routed]));
    int allClauses = OpenSearchSearchService.BuildFilters(AllFilters).Count;

    List<string> clauses = FilterClauses(body, facet);

    // The routed count adds its own tags clause after the other filters.
    int expected = facet == OpenSearchFacetsQuery.RoutedToMeAggregation ? allClauses : allClauses - 1;
    Assert.Equal(expected, clauses.Count);
    Assert.Equal(facet == OpenSearchFacetsQuery.RoutedToMeAggregation ? 1 : 0, clauses.Count(c => c.Contains(ownFragment, StringComparison.Ordinal)));
    Assert.True(HasField(clauses, "file_name"));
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

    List<string> clauses = FilterClauses(Build(Request(filters)), OpenSearchFacetsQuery.UploadedAggregation);

    Assert.Equal(
      [
        """{"match":{"file_name":{"query":"x","operator":"and"}}}""",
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
    Assert.NotNull(aggs?["none"]?["aggs"]?["bundles"]);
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
    Assert.NotNull(body["aggs"]?[OpenSearchFacetsQuery.RoutedToMeAggregation]?["aggs"]?["bundles"]);
  }

  [Fact]
  public void Build_RoutedToMeOn_ItsFilterLeftOutOfItsOwnCount()
  {
    JsonObject body = Build(Request(new SheetSearchFilters { RoutedToMe = true, RoutedTagIds = [Routed] }, query: Words, routedCount: [Routed]));

    List<string> clauses = FilterClauses(body, OpenSearchFacetsQuery.RoutedToMeAggregation);

    Assert.Equal(["{\"terms\":{\"tags\":[\"" + Routed + "\"]}}"], clauses);
  }

  [Fact]
  public void Build_TagsWithWords_TopNBySheetsWithTheLimitCountedInBundles()
  {
    JsonNode? top = Build(Request(query: Words, tagLimit: 7))["aggs"]?[OpenSearchFacetsQuery.TagsAggregation]?["aggs"]?["top"];

    Assert.Equal("""{"field":"tags","size":7}""", top?["terms"]?.ToJsonString());
    Assert.NotNull(top?["aggs"]?["bundles"]?["cardinality"]);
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
        + "\"extended_bounds\":{\"min\":\"2026-12-01\",\"max\":\"2026-12-30\"},\"time_zone\":\"Europe/Berlin\"}",
      histogram?["date_histogram"]?.ToJsonString());
    Assert.Contains("\"time_zone\":\"Europe/Berlin\"", FilterClauses(Build(request), OpenSearchFacetsQuery.UploadedAggregation)[0], StringComparison.Ordinal);
  }

  [Fact]
  public void Build_HistogramInUtc_NoTimeZone()
  {
    JsonNode? histogram = Build(Request())["aggs"]?[OpenSearchFacetsQuery.UploadedAggregation]?["aggs"]?["histogram"]?["date_histogram"];

    Assert.Null(histogram?["time_zone"]);
  }

  [Fact]
  public void Build_EveryCount_CardinalityWithThreshold3000()
  {
    string json = Build(Request(new SheetSearchFilters { TagIds = [TagA] }, routedCount: [Routed])).ToJsonString();

    Assert.Contains("""{"cardinality":{"field":"bundle_id","precision_threshold":3000}}""", json, StringComparison.Ordinal);
    Assert.DoesNotContain("40000", json, StringComparison.Ordinal);
  }

  [Fact]
  public void Build_BlankQueryNoFilters_TypeTagsAndRoutedCountAnchorsTheOthersBundles()
  {
    JsonObject body = Build(Request(routedCount: [Routed]));
    JsonNode? aggs = body["aggs"];

    // Document type, tags and routed: the anchor term in the filter, no cardinality under them.
    Assert.Equal([AnchorTerm], FilterClauses(body, OpenSearchFacetsQuery.DocumentTypesAggregation));
    Assert.Equal([AnchorTerm], FilterClauses(body, OpenSearchFacetsQuery.TagsAggregation));
    Assert.Equal(AnchorTerm, FilterClauses(body, OpenSearchFacetsQuery.RoutedToMeAggregation)[^1]);
    Assert.All(AnchorFacets, facet => Assert.DoesNotContain("cardinality", aggs?[facet]?.ToJsonString(), StringComparison.Ordinal));
    Assert.Null(aggs?[OpenSearchFacetsQuery.RoutedToMeAggregation]?["aggs"]);
    Assert.Equal("""{"terms":{"field":"tags","size":10}}""", aggs?[OpenSearchFacetsQuery.TagsAggregation]?["aggs"]?["top"]?.ToJsonString());

    // File type, uploaders and the histogram keep counting bundles, without the anchor term.
    Assert.All(BundleFacets, facet =>
    {
      Assert.Contains("cardinality", aggs?[facet]?.ToJsonString(), StringComparison.Ordinal);
      Assert.DoesNotContain("bundle_anchor", aggs?[facet]?.ToJsonString(), StringComparison.Ordinal);
    });
  }

  [Fact]
  public void Build_BlankQueryNoFilters_NoTypeAndSelectedTagsCountAnchors()
  {
    JsonNode? aggs = Build(Request(new SheetSearchFilters { TagIds = [TagA] }))["aggs"];

    Assert.Equal("""{"missing":{"field":"document_type"}}""", aggs?[OpenSearchFacetsQuery.DocumentTypesAggregation]?["aggs"]?["none"]?.ToJsonString());
    Assert.Null(aggs?[OpenSearchFacetsQuery.TagsAggregation]?["aggs"]?["selected"]?["aggs"]);
    Assert.NotNull(aggs?[OpenSearchFacetsQuery.TagsAggregation]?["aggs"]?["selected"]?["terms"]?["include"]);
  }

  [Fact]
  public void Build_SelectedTypeAndDocumentNumber_TagsStillOnAnchors()
  {
    JsonObject body = Build(Request(new SheetSearchFilters { DocumentTypeIds = [TypeA], IncludeUntyped = true, DocumentNumbers = [42] }));

    List<string> clauses = FilterClauses(body, OpenSearchFacetsQuery.TagsAggregation);

    Assert.Equal(AnchorTerm, clauses[^1]);
    Assert.True(HasField(clauses, "document_type"));
    Assert.True(HasField(clauses, "doc_number"));
    Assert.DoesNotContain("cardinality", body["aggs"]?[OpenSearchFacetsQuery.TagsAggregation]?.ToJsonString(), StringComparison.Ordinal);
  }

  public static TheoryData<string, SheetSearchFilters, string> FallbackCases => new()
  {
    { "content type", new SheetSearchFilters { ContentTypes = ["application/pdf"] }, string.Empty },
    { "uploader", new SheetSearchFilters { UploadedBy = ["p-1"] }, string.Empty },
    { "uploaded range", new SheetSearchFilters { UploadedFrom = new DateOnly(2026, 12, 1) }, string.Empty },
    { "file name", new SheetSearchFilters { FileName = "invoice" }, string.Empty },
    { "author", new SheetSearchFilters { Author = "Lee" }, string.Empty },
    { "created date", new SheetSearchFilters { CreatedTo = new DateOnly(2026, 12, 1) }, string.Empty },
    { "file metadata", new SheetSearchFilters { FileMeta = [new MetadataEntry("title", "x")] }, string.Empty },
    { "words in q", SheetSearchFilters.None, Words },
  };

  [Theory]
  [MemberData(nameof(FallbackCases))]
  public void Build_SheetLevelFilterOrWords_TypeTagsAndRoutedCountBundles(string scenario, SheetSearchFilters filters, string query)
  {
    JsonObject body = Build(Request(filters, query: query, routedCount: [Routed]));

    foreach (string facet in AnchorFacets)
    {
      string json = body["aggs"]?[facet]?.ToJsonString() ?? string.Empty;
      Assert.True(json.Contains("cardinality", StringComparison.Ordinal), $"{scenario}: {facet} has no cardinality");
      Assert.False(json.Contains("bundle_anchor", StringComparison.Ordinal), $"{scenario}: {facet} counts anchors");
    }
  }

  [Theory]
  [InlineData(0, 10)]
  [InlineData(10, 0)]
  public void Build_LimitBelowOne_ThrowsArgumentOutOfRangeException(int tagLimit, int uploaderLimit)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchFacetsQuery.Build(Request(tagLimit: tagLimit, uploaderLimit: uploaderLimit), Tokens));
  }

  [Fact]
  public void Parse_Response_ReadsEveryFacetAndMergesTopAndSelected()
  {
    const string json = """
      {"took":17,"aggregations":{
        "document_types":{"doc_count":9,"values":{"buckets":[{"key":"t1","doc_count":5,"bundles":{"value":3}}]},"none":{"doc_count":2,"bundles":{"value":2}}},
        "file_types":{"doc_count":9,"values":{"buckets":[{"key":"application/pdf","doc_count":9,"bundles":{"value":5}}]}},
        "tags":{"doc_count":9,"top":{"buckets":[{"key":"g1","doc_count":4,"bundles":{"value":4}},{"key":"g2","doc_count":2,"bundles":{"value":1}}]},
                "selected":{"buckets":[{"key":"g2","doc_count":2,"bundles":{"value":1}},{"key":"g9","doc_count":1,"bundles":{"value":1}}]}},
        "uploaders":{"doc_count":9,"top":{"buckets":[{"key":"p1","doc_count":9,"bundles":{"value":5}}]},"selected":{"buckets":[]}},
        "routed_to_me":{"doc_count":3,"bundles":{"value":2}},
        "uploaded":{"doc_count":9,"histogram":{"buckets":[{"key_as_string":"2026-12-01","key":1,"doc_count":0,"bundles":{"value":0}},{"key_as_string":"2026-12-02","key":2,"doc_count":9,"bundles":{"value":5}}]}}
      }}
      """;

    SheetFacetResult result = OpenSearchFacetsQuery.Parse(json, HistogramInterval.Day);

    Assert.Equal([new FacetCount("t1", 3), new FacetCount(null, 2)], result.DocumentTypes);
    Assert.Equal([new FacetCount("application/pdf", 5)], result.FileTypes);
    Assert.Equal([new FacetCount("g1", 4), new FacetCount("g2", 1), new FacetCount("g9", 1)], result.Tags);
    Assert.Equal([new FacetCount("p1", 5)], result.Uploaders);
    Assert.Equal(2, result.RoutedToMe);
    Assert.Equal(HistogramInterval.Day, result.Uploaded.Interval);
    Assert.Equal([new HistogramBucket(new DateOnly(2026, 12, 1), 0), new HistogramBucket(new DateOnly(2026, 12, 2), 5)], result.Uploaded.Buckets);
    Assert.Equal(17, result.TookMs);
  }

  [Fact]
  public void Parse_AnchorCounts_ReadsDocCountWhenThereIsNoBundleCount()
  {
    const string json = """
      {"took":2,"aggregations":{
        "document_types":{"doc_count":9,"values":{"buckets":[{"key":"t1","doc_count":5}]},"none":{"doc_count":2}},
        "tags":{"doc_count":9,"top":{"buckets":[{"key":"g1","doc_count":4}]},"selected":{"buckets":[{"key":"g9","doc_count":1}]}},
        "routed_to_me":{"doc_count":3}
      }}
      """;

    SheetFacetResult result = OpenSearchFacetsQuery.Parse(json, HistogramInterval.Day);

    Assert.Equal([new FacetCount("t1", 5), new FacetCount(null, 2)], result.DocumentTypes);
    Assert.Equal([new FacetCount("g1", 4), new FacetCount("g9", 1)], result.Tags);
    Assert.Equal(3, result.RoutedToMe);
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
    RecordingHttpMessageHandler handler = new("""{"took":4,"aggregations":{"file_types":{"values":{"buckets":[{"key":"image/png","bundles":{"value":2}}]}}}}""");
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