using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Engines;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class PreviousRequestsTests
{
  private static readonly string[] Tokens = ["user_a", "dept_b"];

  // Recorded from production's own builder before SEARCH-24.
  public static TheoryData<BundleQueryKind, string> Recorded => new()
  {
    {
      BundleQueryKind.Facets,
      """
      {"size":0,"track_total_hits":false,"query":{"bool":{"must":{"match_all":{}},"filter":[{"terms":{"access_tokens":["user_a","dept_b"]}}]}},"aggs":{"document_types":{"filter":{"bool":{"filter":[{"term":{"bundle_anchor":true}}]}},"aggs":{"values":{"terms":{"field":"document_type","size":200}},"none":{"missing":{"field":"document_type"}}}},"file_types":{"filter":{"match_all":{}},"aggs":{"values":{"terms":{"field":"content_type","size":50},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"tags":{"filter":{"bool":{"filter":[{"term":{"bundle_anchor":true}}]}},"aggs":{"top":{"terms":{"field":"tags","size":10}}}},"uploaders":{"filter":{"match_all":{}},"aggs":{"top":{"terms":{"field":"uploaded_by","size":10},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"uploaded":{"filter":{"bool":{"filter":[{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-11-01","lte":"2026-11-30||/d"}}}]}},"aggs":{"histogram":{"date_histogram":{"field":"uploaded_at","calendar_interval":"day","format":"yyyy-MM-dd","min_doc_count":0,"extended_bounds":{"min":"2026-11-01","max":"2026-11-30"}},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}}}}
      """
    },
    {
      BundleQueryKind.FacetsFiltered,
      """
      {"size":0,"track_total_hits":false,"query":{"bool":{"must":{"match_all":{}},"filter":[{"terms":{"access_tokens":["user_a","dept_b"]}}]}},"aggs":{"document_types":{"filter":{"bool":{"filter":[{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-11-01","lte":"2026-11-30||/d"}}},{"terms":{"tags":["0dba562e-3053-00c8-a709-7aaadcadf3db"]}}]}},"aggs":{"values":{"terms":{"field":"document_type","size":200},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}},"none":{"missing":{"field":"document_type"},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"file_types":{"filter":{"bool":{"filter":[{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-11-01","lte":"2026-11-30||/d"}}},{"terms":{"document_type":["618bf8b3-cd0c-910c-e461-63f4ab5aa3ac"]}},{"terms":{"tags":["0dba562e-3053-00c8-a709-7aaadcadf3db"]}}]}},"aggs":{"values":{"terms":{"field":"content_type","size":50},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"tags":{"filter":{"bool":{"filter":[{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-11-01","lte":"2026-11-30||/d"}}},{"terms":{"document_type":["618bf8b3-cd0c-910c-e461-63f4ab5aa3ac"]}}]}},"aggs":{"top":{"terms":{"field":"tags","size":10},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}},"selected":{"terms":{"field":"tags","size":1,"include":["0dba562e-3053-00c8-a709-7aaadcadf3db"]},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"uploaders":{"filter":{"bool":{"filter":[{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-11-01","lte":"2026-11-30||/d"}}},{"terms":{"document_type":["618bf8b3-cd0c-910c-e461-63f4ab5aa3ac"]}},{"terms":{"tags":["0dba562e-3053-00c8-a709-7aaadcadf3db"]}}]}},"aggs":{"top":{"terms":{"field":"uploaded_by","size":10},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"uploaded":{"filter":{"bool":{"filter":[{"terms":{"document_type":["618bf8b3-cd0c-910c-e461-63f4ab5aa3ac"]}},{"terms":{"tags":["0dba562e-3053-00c8-a709-7aaadcadf3db"]}},{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-11-01","lte":"2026-11-30||/d"}}}]}},"aggs":{"histogram":{"date_histogram":{"field":"uploaded_at","calendar_interval":"day","format":"yyyy-MM-dd","min_doc_count":0,"extended_bounds":{"min":"2026-11-01","max":"2026-11-30"}},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}}}}
      """
    },
    {
      BundleQueryKind.FacetsTwoWords,
      """
      {"size":0,"track_total_hits":false,"query":{"bool":{"must":{"simple_query_string":{"query":"acme warranty","fields":["title^3","page_text","barcodes","file_name","file_title","file_author","file_subject","file_keywords","file_meta_text"],"default_operator":"and","flags":"AND|OR|NOT|PREFIX|PHRASE|PRECEDENCE|WHITESPACE|ESCAPE","lenient":true}},"filter":[{"terms":{"access_tokens":["user_a","dept_b"]}}]}},"aggs":{"document_types":{"filter":{"match_all":{}},"aggs":{"values":{"terms":{"field":"document_type","size":200},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}},"none":{"missing":{"field":"document_type"},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"file_types":{"filter":{"match_all":{}},"aggs":{"values":{"terms":{"field":"content_type","size":50},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"tags":{"filter":{"match_all":{}},"aggs":{"top":{"terms":{"field":"tags","size":10},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"uploaders":{"filter":{"match_all":{}},"aggs":{"top":{"terms":{"field":"uploaded_by","size":10},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}},"uploaded":{"filter":{"bool":{"filter":[{"range":{"uploaded_at":{"format":"strict_date","gte":"2026-11-01","lte":"2026-11-30||/d"}}}]}},"aggs":{"histogram":{"date_histogram":{"field":"uploaded_at","calendar_interval":"day","format":"yyyy-MM-dd","min_doc_count":0,"extended_bounds":{"min":"2026-11-01","max":"2026-11-30"}},"aggs":{"bundles":{"cardinality":{"field":"bundle_id","precision_threshold":3000}}}}}}}}
      """
    },
  };

  [Theory]
  [MemberData(nameof(Recorded))]
  public void BuildFacets_Kind_IsTheRequestProductionSentBeforeSearch24(BundleQueryKind kind, string recorded)
  {
    BundleQuery query = kind == BundleQueryKind.FacetsTwoWords ? new BundleQuery(["acme", "warranty"], [], false) : BundleQuery.Blank;

    JsonObject body = BundleRequests.BuildFacetsToday(kind, query, Tokens, new BenchProperties(TestWorlds.SmallShape));

    Assert.Equal(JsonNode.Parse(recorded)?.ToJsonString(), JsonNode.Parse(body.ToJsonString())?.ToJsonString());
  }

  [Fact]
  public void ParseFacets_BucketsWithAndWithoutABundleCount_CountsBundlesOrDocuments()
  {
    const string json = """
      {"took":5,"aggregations":{
        "document_types":{"values":{"buckets":[{"key":"t1","doc_count":9,"bundles":{"value":4}}]},"none":{"doc_count":2}},
        "tags":{"top":{"buckets":[{"key":"g1","doc_count":3}]}}}}
      """;

    SheetFacetResult result = PreviousRequests.ParseFacets(json, HistogramInterval.Day);

    Assert.Equal([new FacetCount("t1", 4), new FacetCount(null, 2)], result.DocumentTypes);
    Assert.Equal([new FacetCount("g1", 3)], result.Tags);
  }
}