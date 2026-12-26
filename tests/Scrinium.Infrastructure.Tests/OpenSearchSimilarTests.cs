using System.Net;
using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public sealed class OpenSearchSimilarTests
{
  private static readonly Uri Node = new("http://opensearch.test/");
  private static readonly string[] Tokens = ["user_1", "group_2"];
  private static readonly Guid BundleGuid = Guid.Parse("11111111-1111-1111-1111-111111111111");
  private static readonly Guid SheetA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
  private static readonly Guid SheetB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

  [Fact]
  public void BuildSimilarBody_Request_LikesTheBundlesSheetsWithRoutingAndLeavesTheBundleOut()
  {
    JsonObject? body = OpenSearchSearchService.BuildSimilarBody(Request(SheetA, SheetB), Tokens, "scrinium");

    JsonNode? query = body?["query"]?["bool"];
    Assert.Equal(
      """[{"_index":"scrinium","_id":"11111111-1111-1111-1111-111111111111!aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa","routing":"11111111-1111-1111-1111-111111111111"},"""
      + """{"_index":"scrinium","_id":"11111111-1111-1111-1111-111111111111!bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb","routing":"11111111-1111-1111-1111-111111111111"}]""",
      query?["must"]?["more_like_this"]?["like"]?.ToJsonString());
    Assert.Equal("""["page_text"]""", query?["must"]?["more_like_this"]?["fields"]?.ToJsonString());
    Assert.Equal(1, query?["must"]?["more_like_this"]?["min_doc_freq"]?.GetValue<int>());
    Assert.Equal(1, query?["must"]?["more_like_this"]?["min_term_freq"]?.GetValue<int>());
    Assert.Equal(OpenSearchSearchService.SimilarMaxQueryTerms, query?["must"]?["more_like_this"]?["max_query_terms"]?.GetValue<int>());
    Assert.Equal("""[{"terms":{"access_tokens":["user_1","group_2"]}},{"term":{"entry_kind":"sheet"}}]""", query?["filter"]?.ToJsonString());
    Assert.Equal("""[{"term":{"bundle_id":"11111111-1111-1111-1111-111111111111"}}]""", query?["must_not"]?.ToJsonString());
  }

  [Fact]
  public void BuildSimilarBody_Request_CollapsesByBundleBestFirstWithTheLimit()
  {
    JsonObject? body = OpenSearchSearchService.BuildSimilarBody(Request(SheetA) with { Limit = 7 }, Tokens, "scrinium");

    Assert.Equal(7, body?["size"]?.GetValue<int>());
    Assert.Equal("""{"field":"bundle_id"}""", body?["collapse"]?.ToJsonString());
    Assert.Equal("""[{"_score":{"order":"desc"}},{"bundle_id":{"order":"asc"}},{"position":{"order":"asc"}}]""", body?["sort"]?.ToJsonString());
    Assert.False(body?["track_total_hits"]?.GetValue<bool>());
    Assert.Null(body?["highlight"]);
  }

  [Fact]
  public void BuildSimilarBody_SameSheetTwice_LikesItOnce()
  {
    JsonObject? body = OpenSearchSearchService.BuildSimilarBody(Request(SheetA, SheetA), Tokens, "scrinium");

    Assert.Single(body?["query"]?["bool"]?["must"]?["more_like_this"]?["like"]?.AsArray() ?? []);
  }

  public static TheoryData<string[]> NoUsableTokens => new([], [" ", ""]);

  [Theory]
  [MemberData(nameof(NoUsableTokens))]
  public void BuildSimilarBody_NoUsableTokens_ReturnsNull(string[] tokens)
  {
    Assert.Null(OpenSearchSearchService.BuildSimilarBody(Request(SheetA), tokens, "scrinium"));
  }

  [Fact]
  public void BuildSimilarBody_NoSheets_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchSearchService.BuildSimilarBody(Request(), Tokens, "scrinium"));
  }

  [Fact]
  public void BuildSimilarBody_ZeroLimit_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchSearchService.BuildSimilarBody(Request(SheetA) with { Limit = 0 }, Tokens, "scrinium"));
  }

  [Fact]
  public async Task FindSimilarAsync_Response_PostsToTheIndexAndReadsHitsWithTheirCountAsTotal()
  {
    Guid other = Guid.NewGuid();
    Guid otherSheet = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$"""
      {"took":3,"hits":{"hits":[{"_source":{"sheet_id":"{{{otherSheet}}}","bundle_id":"{{{other}}}","position":1024,"doc_number":10500,"file_name":"Lease.pdf"}}]}}
      """);

    SheetSearchResult result = await CreateService(handler).FindSimilarAsync(Request(SheetA), Tokens, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Post, method);
    Assert.Equal("http://opensearch.test/scrinium/_search", uri.ToString());
    Assert.Equal(1, result.Total);
    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Equal(otherSheet, hit.SheetId.Value);
    Assert.Equal(other, hit.BundleId.Value);
    Assert.Equal(10500, hit.DocumentNumber);
    Assert.Equal("Lease.pdf", hit.FileName);
    Assert.Null(hit.Snippet);
  }

  [Fact]
  public async Task FindSimilarAsync_NoTokens_ReturnsEmptyWithoutARequest()
  {
    RecordingHttpMessageHandler handler = new();

    SheetSearchResult result = await CreateService(handler).FindSimilarAsync(Request(SheetA), [], TestContext.Current.CancellationToken);

    Assert.Same(SheetSearchResult.Empty, result);
    Assert.Empty(handler.Requests);
  }

  [Fact]
  public async Task FindSimilarAsync_ErrorStatus_ThrowsHttpRequestException()
  {
    OpenSearchSearchService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.BadRequest));

    await Assert.ThrowsAsync<HttpRequestException>(() => service.FindSimilarAsync(Request(SheetA), Tokens, TestContext.Current.CancellationToken));
  }

  private static SimilarSearchRequest Request(params Guid[] sheets) =>
    new(Identity.FromGuid(BundleGuid), sheets.Select(Identity.FromGuid).ToList(), 10);

  private static OpenSearchSearchService CreateService(RecordingHttpMessageHandler handler) =>
    TestSearchService.Create(new HttpClient(handler) { BaseAddress = Node }, "scrinium");
}