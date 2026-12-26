using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Engines;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class BundleRequestsTests
{
  private static readonly string[] Tokens = ["user_a", "dept_b"];
  private static readonly string[] BundleIds = ["b1", "b2"];
  private static readonly BundleQuery TwoWords = new(["acme", "warranty"], [], false);

  [Fact]
  public void Text_Query_JoinsWordsPhrasesAndExcludedWords()
  {
    Assert.Equal(string.Empty, BundleQuery.Blank.Text);
    Assert.Equal("acme warranty", TwoWords.Text);
    Assert.Equal("\"acme warranty\"", (TwoWords with { IsPhrase = true }).Text);
    BundleQuery excluded = new(["acme"], ["warranty"], false);
    Assert.Equal("acme -warranty", excluded.Text);
    Assert.Equal("acme", excluded.PageText);
  }

  [Fact]
  public void BuildToday_Words_IsTheRequestProductionSentBeforeSearch24()
  {
    // Recorded from production's own builder before the change.
    const string recorded = """
      {"from":0,"size":50,"query":{"bool":{"must":{"simple_query_string":{"query":"acme warranty","fields":["title^3","page_text","barcodes","file_name","file_title","file_author","file_subject","file_keywords","file_meta_text"],"default_operator":"and","flags":"AND|OR|NOT|PREFIX|PHRASE|PRECEDENCE|WHITESPACE|ESCAPE","lenient":true}},"filter":[{"terms":{"access_tokens":["user_a","dept_b"]}}],"should":[{"constant_score":{"filter":{"simple_query_string":{"query":"acme warranty","fields":["title"],"default_operator":"and","flags":"AND|OR|NOT|PREFIX|PHRASE|PRECEDENCE|WHITESPACE|ESCAPE"}},"boost":100}}]}},"collapse":{"field":"bundle_id","inner_hits":{"name":"pages","size":20,"_source":["sheet_id","position"],"sort":[{"position":{"order":"asc"}}]}},"sort":[{"_score":{"order":"desc"}},{"bundle_id":{"order":"asc"}},{"position":{"order":"asc"}}],"_source":["sheet_id","bundle_id","position","doc_number","file_name","content_type","uploaded_at","file_title","file_author","title","document_type","tags","page_count"],"track_total_hits":true,"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":40000}}},"highlight":{"pre_tags":["\uE000"],"post_tags":["\uE001"],"fields":{"page_text":{"type":"unified","number_of_fragments":1,"fragment_size":160}}}}
      """;

    Assert.Equal(JsonNode.Parse(recorded)?.ToJsonString(), JsonNode.Parse(BundleRequests.BuildToday(TwoWords, Tokens, 50).ToJsonString())?.ToJsonString());
  }

  [Fact]
  public void BuildFirst_TwoWords_SearchesEntriesWithTheAccessFilterAndCountsThemExactly()
  {
    JsonObject body = BundleRequests.BuildFirst(TwoWords, Tokens, 50);

    JsonNode? main = body["query"]?["bool"];
    Assert.Equal("""[{"terms":{"access_tokens":["user_a","dept_b"]}},{"term":{"doc_type":"bundle"}}]""", main?["filter"]?.ToJsonString());
    List<string?> fields = main?["must"]?["simple_query_string"]?["fields"]?.AsArray().Select(f => f?.GetValue<string>()).ToList() ?? [];
    Assert.Contains("bundle_text", fields);
    Assert.DoesNotContain("page_text", fields);
    Assert.Equal("and", main?["must"]?["simple_query_string"]?["default_operator"]?.GetValue<string>());
    Assert.Equal("""["_score","bundle_id"]""", new JsonArray(body["sort"]!.AsArray().Select(s => (JsonNode?)JsonValue.Create(s!.AsObject().First().Key)).ToArray()).ToJsonString());
    Assert.True(body["track_total_hits"]?.GetValue<bool>());
    Assert.Null(body["collapse"]);
    Assert.Null(body["aggs"]);
    Assert.Null(body["highlight"]);
  }

  [Fact]
  public void BuildFirst_TwoWords_AddsAFixedBonusWithinOnePage()
  {
    JsonArray should = BundleRequests.BuildFirst(TwoWords, Tokens, 50)["query"]!["bool"]!["should"]!.AsArray();

    JsonNode? together = should[^1]?["constant_score"];
    Assert.Equal(BundleRequests.TogetherBonus, together?["boost"]?.GetValue<int>());
    Assert.Equal("acme warranty", together?["filter"]?["match_phrase"]?["bundle_text"]?["query"]?.GetValue<string>());
    Assert.True(together?["filter"]?["match_phrase"]?["bundle_text"]?["slop"]?.GetValue<int>() < BundleRequests.PageGap);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void BuildFirst_OneWordOrPhrase_HasNoTogetherBonus(bool phrase)
  {
    BundleQuery query = phrase ? TwoWords with { IsPhrase = true } : new BundleQuery(["acme"], [], false);

    JsonObject body = BundleRequests.BuildFirst(query, Tokens, 50);

    Assert.DoesNotContain("match_phrase", body.ToJsonString(), StringComparison.Ordinal);
  }

  [Fact]
  public void BuildSecond_ExcludedWord_AsksForAnyRequiredWordOnTheGivenBundlesPages()
  {
    JsonObject body = BundleRequests.BuildSecond(new BundleQuery(["acme"], ["warranty"], false), BundleIds, Tokens);

    JsonNode? main = body["query"]?["bool"];
    Assert.Equal("acme", main?["must"]?["simple_query_string"]?["query"]?.GetValue<string>());
    Assert.Equal("or", main?["must"]?["simple_query_string"]?["default_operator"]?.GetValue<string>());
    Assert.Equal("""["page_text","barcodes"]""", main?["must"]?["simple_query_string"]?["fields"]?.ToJsonString());
    Assert.Equal(
      """[{"terms":{"access_tokens":["user_a","dept_b"]}},{"term":{"doc_type":"sheet"}},{"terms":{"bundle_id":["b1","b2"]}}]""",
      main?["filter"]?.ToJsonString());
    Assert.Equal(2, body["size"]?.GetValue<int>());
    Assert.NotNull(body["collapse"]?["inner_hits"]);
    Assert.NotNull(body["highlight"]);
    Assert.Null(body["aggs"]);
  }

  [Fact]
  public void BuildSecond_BlankQueryOrNoBundles_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => BundleRequests.BuildSecond(BundleQuery.Blank, BundleIds, Tokens));
    Assert.Throws<ArgumentException>(() => BundleRequests.BuildSecond(TwoWords, [], Tokens));
  }

  [Fact]
  public void Build_NoTokens_ThrowsArgumentException()
  {
    BenchProperties properties = new(TestWorlds.SmallShape);

    Assert.Throws<ArgumentException>(() => BundleRequests.BuildFirst(TwoWords, [], 50));
    Assert.Throws<ArgumentException>(() => BundleRequests.BuildSecond(TwoWords, BundleIds, []));
    Assert.Throws<ArgumentException>(() => BundleRequests.BuildFacets(BundleQueryKind.Facets, BundleQuery.Blank, [], properties));
  }

  [Theory]
  [InlineData(BundleQueryKind.Facets)]
  [InlineData(BundleQueryKind.FacetsFiltered)]
  [InlineData(BundleQueryKind.FacetsTwoWords)]
  public void BuildFacets_Kind_KeepsEveryFacetWithoutCardinalityOrAnchors(BundleQueryKind kind)
  {
    BenchProperties properties = new(TestWorlds.SmallShape);
    BundleQuery query = kind == BundleQueryKind.FacetsTwoWords ? TwoWords : BundleQuery.Blank;

    JsonObject today = BundleRequests.BuildFacetsToday(kind, query, Tokens, properties);
    JsonObject body = BundleRequests.BuildFacets(kind, query, Tokens, properties);

    string json = body.ToJsonString();
    Assert.DoesNotContain("cardinality", json, StringComparison.Ordinal);
    Assert.DoesNotContain("bundle_anchor", json, StringComparison.Ordinal);
    Assert.DoesNotContain("page_text", json, StringComparison.Ordinal);
    Assert.Equal(today["aggs"]?.AsObject().Select(a => a.Key), body["aggs"]?.AsObject().Select(a => a.Key));
    Assert.Equal("""{"term":{"doc_type":"bundle"}}""", body["query"]?["bool"]?["filter"]?[1]?.ToJsonString());
  }

  [Fact]
  public void BuildFacetsToday_SearchKind_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => BundleRequests.BuildFacetsToday(BundleQueryKind.TwoWords, TwoWords, Tokens, new BenchProperties(TestWorlds.SmallShape)));
  }

  [Fact]
  public void ParseFirst_Response_ReadsTookTotalAndBundles()
  {
    SelectResult result = BundleRequests.ParseFirst("""{"took":7,"hits":{"total":{"value":12},"hits":[{"_source":{"bundle_id":"b2"}},{"_source":{"bundle_id":"b1"}}]}}""", 9);

    Assert.Equal(new SelectResult(7, 12, 9, result.BundleIds), result);
    Assert.Equal(["b2", "b1"], result.BundleIds);
  }

  [Fact]
  public void ParseSecond_Response_ReadsEachBundlesMatchingPagesAndSnippet()
  {
    const string json = """
      {"took":3,"hits":{"hits":[
        {"_source":{"bundle_id":"b1"},"highlight":{"page_text":["x"]},"inner_hits":{"pages":{"hits":{"total":{"value":4}}}}},
        {"_source":{"bundle_id":"b2"},"inner_hits":{"pages":{"hits":{"total":{"value":1}}}}}]}}
      """;

    (int took, IReadOnlyList<PageHit> hits) = BundleRequests.ParseSecond(json);

    Assert.Equal(3, took);
    Assert.Equal([new PageHit("b1", 4, true), new PageHit("b2", 1, false)], hits);
  }

  [Fact]
  public void BuildCreateIndexBody_BundleEntries_KeepsTheBundleTextOutOfTheSource()
  {
    JsonNode? mappings = OpenSearchBenchEngine.BuildCreateIndexBody(IndexLayout.BundleEntries)["mappings"];

    Assert.Equal(BundleRequests.PageGap, mappings?["properties"]?["bundle_text"]?["position_increment_gap"]?.GetValue<int>());
    Assert.Equal("""["bundle_text"]""", mappings?["_source"]?["excludes"]?.ToJsonString());
    Assert.Null(OpenSearchBenchEngine.BuildCreateIndexBody()["mappings"]?["_source"]);
  }

  [Fact]
  public void DocumentsOf_BundleEntries_StartsWithTheEntryOfAllPages()
  {
    BenchWorld world = TestWorlds.HandBuilt();
    BenchDocuments documents = new(world);
    BenchBundle bundle = world.Bundles[0];

    IReadOnlyList<Dictionary<string, object>> built = documents.DocumentsOf(bundle, IndexLayout.BundleEntries);

    Assert.Equal(3, built.Count);
    Dictionary<string, object> entry = built[0];
    Assert.Equal("bundle", entry["doc_type"]);
    Assert.Equal(new object[] { built[1]["page_text"], built[2]["page_text"] }, (object[])entry["bundle_text"]);
    Assert.Equal(built[1]["sheet_id"], entry["sheet_id"]);
    Assert.Equal(["dept_a"], (string[])entry["access_tokens"]);
    Assert.Equal(built[1]["file_name"], entry["file_name"]);
    Assert.False(entry.ContainsKey("page_text"));
    Assert.All(built.Skip(1), s => Assert.Equal("sheet", s["doc_type"]));
    Assert.All(built, d => Assert.False(d.ContainsKey("bundle_anchor")));
  }

  [Fact]
  public void DocumentsOf_SheetsOnly_HoldsProductionFieldsAndTheFormerAnchorFlag()
  {
    BenchWorld world = TestWorlds.HandBuilt();

    IReadOnlyList<Dictionary<string, object>> built = new BenchDocuments(world).DocumentsOf(world.Bundles[1], IndexLayout.SheetsOnly);

    Assert.Equal(2, built.Count);
    Assert.All(built, d => Assert.All(d.Keys, k => Assert.Contains(k, OpenSearchMapping.Fields.Select(f => f.Name).Append(BenchFields.BundleAnchor))));
    Assert.True((bool)built[0]["bundle_anchor"]);
  }

  [Theory]
  [InlineData(IndexLayout.Acl, 11)]
  [InlineData(IndexLayout.SheetsOnly, 6)]
  [InlineData(IndexLayout.BundleEntries, 9)]
  public void DocumentCount_Layout_CountsWhatDocumentsOfBuilds(IndexLayout layout, long expected)
  {
    BenchWorld world = TestWorlds.HandBuilt();
    BenchDocuments documents = new(world);
    int containers = layout == IndexLayout.Acl ? world.Containers.Count : 0;

    Assert.Equal(expected, IndexLoader.DocumentCount(world, layout));
    Assert.Equal(expected, containers + world.Bundles.Sum(b => documents.DocumentsOf(b, layout).Count));
  }
}