using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.SearchBenchmark.Engines;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class OpenSearchBenchEngineTests
{
  private static readonly string[] Tokens = ["user_a", "dept_b"];

  [Fact]
  public void BuildCreateIndexBody_Always_AddsTheBenchFieldsWithRefreshOffWhileLoading()
  {
    JsonObject body = OpenSearchBenchEngine.BuildCreateIndexBody();

    Assert.Equal("-1", body["settings"]?["index"]?["refresh_interval"]?.GetValue<string>());
    JsonNode? properties = body["mappings"]?["properties"];
    Assert.Equal("keyword", properties?[BenchFields.SheetTokens]?["type"]?.GetValue<string>());
    Assert.Equal("boolean", properties?[BenchFields.Override]?["type"]?.GetValue<string>());
    Assert.False(properties?[BenchFields.Meta]?["index"]?.GetValue<bool>());
    Assert.Equal("strict", body["mappings"]?["dynamic"]?.GetValue<string>());
  }

  [Fact]
  public void BuildBulkBody_Sheet_IsRoutedByItsBundleAndCopiesItsTokensToAccessTokens()
  {
    Dictionary<string, object> sheet = new() { ["id"] = "b1!s1", ["bundle_id"] = "b1", [BenchFields.SheetTokens] = Tokens };

    string[] lines = OpenSearchBenchEngine.BuildBulkBody([sheet]).TrimEnd('\n').Split('\n');

    Assert.Equal("""{"index":{"_id":"b1!s1","routing":"b1"}}""", lines[0]);
    using (JsonDocument doc = JsonDocument.Parse(lines[1]))
    {
      Assert.Equal(Tokens, doc.RootElement.GetProperty("access_tokens").EnumerateArray().Select(t => t.GetString()));
    }

    Assert.False(sheet.ContainsKey("access_tokens"));
  }

  [Fact]
  public void BuildBulkBody_DocumentWithoutBundle_IsRoutedByItsId()
  {
    string[] lines = OpenSearchBenchEngine.BuildBulkBody([new() { ["id"] = "container!c1", ["doc_type"] = "bench_container" }]).TrimEnd('\n').Split('\n');

    Assert.Equal("""{"index":{"_id":"container!c1","routing":"container!c1"}}""", lines[0]);
    Assert.DoesNotContain("access_tokens", lines[1], StringComparison.Ordinal);
  }

  [Fact]
  public void BuildBulkBody_DocumentWithoutId_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchBenchEngine.BuildBulkBody([new() { ["bundle_id"] = "b1" }]));
  }

  [Fact]
  public void BuildSearchBody_WordQuery_IsTheProductionBodyWithoutHighlightAndWithTheRows()
  {
    JsonObject body = OpenSearchBenchEngine.BuildSearchBody(QueryKind.CommonWord, "alpha", Tokens, 50);

    Assert.Null(body["highlight"]);
    Assert.Equal(50, body["size"]?.GetValue<int>());
    Assert.Equal("""{"terms":{"access_tokens":["user_a","dept_b"]}}""", body["query"]?["bool"]?["filter"]?[0]?.ToJsonString());
    Assert.Equal(20, body["collapse"]?["inner_hits"]?["size"]?.GetValue<int>());
    Assert.Null(body["aggs"]?[OpenSearchBenchEngine.FacetAggregation]);
  }

  [Theory]
  [InlineData(RequestShape.Before, false, false)]
  [InlineData(RequestShape.MatchingPages, true, false)]
  [InlineData(RequestShape.ExactSheetCount, false, true)]
  public void BuildSearchBody_Shape_SetsInnerHitsAndTheSheetCount(RequestShape shape, bool innerHits, bool countsSheets)
  {
    JsonObject body = OpenSearchBenchEngine.BuildSearchBody(QueryKind.CommonWord, "alpha", Tokens, 50, shape);

    Assert.Equal(innerHits, body["collapse"]?["inner_hits"] is not null);
    Assert.Equal(countsSheets, body["track_total_hits"]?.GetValue<bool>());
  }

  [Fact]
  public void BuildSearchBody_Production_IsWhatTheSearchServiceSends()
  {
    JsonObject body = OpenSearchBenchEngine.BuildSearchBody(QueryKind.CommonWord, "alpha", Tokens, 50, RequestShape.Production);
    JsonObject? production = OpenSearchSearchService.BuildSearchBody(new SheetSearchRequest("alpha", 0, 50, SheetSearchFilters.None, MatchingPages: RequestShapes.MatchingPagesPerHit), Tokens);
    production?.Remove("highlight");

    Assert.Equal(production?.ToJsonString(), body.ToJsonString());
  }

  [Fact]
  public void BuildSearchBody_UnknownShape_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchBenchEngine.BuildSearchBody(QueryKind.All, null, Tokens, 50, (RequestShape)99));
  }

  [Fact]
  public void BuildSearchBody_Facet_AddsExtensionsCountedByBundles()
  {
    JsonObject body = OpenSearchBenchEngine.BuildSearchBody(QueryKind.Facet, null, Tokens, 50);

    Assert.Equal(
      """{"terms":{"field":"file_ext"},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":40000}}}}""",
      body["aggs"]?[OpenSearchBenchEngine.FacetAggregation]?.ToJsonString());
    Assert.Equal("""{"match_all":{}}""", body["query"]?["bool"]?["must"]?.ToJsonString());
  }

  [Fact]
  public void BuildSearchBody_NoTokens_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchBenchEngine.BuildSearchBody(QueryKind.All, null, [], 50));
  }

  [Fact]
  public void ParseSearch_Response_ReadsTookTheBundleCountAndTheBundleIds()
  {
    const string body = """{"took":12,"hits":{"hits":[{"_source":{"bundle_id":"b2"}},{"_source":{"bundle_id":"b1"}}]},"aggregations":{"bundles":{"value":345}}}""";

    SelectResult result = OpenSearchBenchEngine.ParseSearch(body, 20.5, readBundleIds: true);

    Assert.Equal(new SelectResult(12, 345, 20.5, result.BundleIds), result);
    Assert.Equal(["b2", "b1"], result.BundleIds);
  }

  [Fact]
  public void ParseSearch_NoCount_ThrowsKeyNotFoundException()
  {
    Assert.Throws<KeyNotFoundException>(() => OpenSearchBenchEngine.ParseSearch("""{"took":1,"hits":{"hits":[]}}""", 1, false));
  }

  [Fact]
  public void ParseSystemInfo_Responses_ReadVersionProcessorsMemoryAndHeap()
  {
    EngineSystemInfo info = OpenSearchBenchEngine.ParseSystemInfo(
      """{"version":{"number":"3.10.1"}}""",
      """{"nodes":{"n1":{"os":{"mem":{"total_in_bytes":8000}},"jvm":{"mem":{"heap_used_in_bytes":100,"heap_max_in_bytes":400}}}}}""",
      """{"nodes":{"n1":{"os":{"available_processors":8}}}}""");

    Assert.Equal(new EngineSystemInfo("3.10.1", 8, 8000, 100, 400), info);
  }

  [Fact]
  public void ParseSystemInfo_MissingParts_ReadAsZeroOrUnknown()
  {
    Assert.Equal(new EngineSystemInfo("unknown", 0, 0, 0, 0), OpenSearchBenchEngine.ParseSystemInfo("{}", "{}", """{"nodes":{}}"""));
  }

  [Fact]
  public void ConcurrentSearchNote_SettingAtSeveralLevels_ReportsTheMostSpecificOnce()
  {
    const string settings = """
      {"persistent":{"search.concurrent_segment_search.mode":"all"},"transient":{},
       "defaults":{"search.concurrent_segment_search.mode":"auto","search.concurrent_segment_search.enabled":"false","search.max_buckets":"65535"}}
      """;

    Assert.Equal(
      "search.concurrent_segment_search.enabled=false, search.concurrent_segment_search.mode=all",
      OpenSearchBenchEngine.ConcurrentSearchNote(settings));
  }

  [Fact]
  public void ConcurrentSearchNote_NoSetting_SaysSo()
  {
    Assert.Equal("concurrent segment search: not reported", OpenSearchBenchEngine.ConcurrentSearchNote("""{"defaults":{}}"""));
  }
}