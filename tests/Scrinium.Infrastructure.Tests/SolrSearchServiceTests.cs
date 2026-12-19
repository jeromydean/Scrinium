using System.Net;
using System.Text.Json;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrSearchServiceTests
{
  private static readonly Uri SolrCore = new("http://solr.test/solr/scrinium/");
  private static readonly string[] Tokens = ["user_1"];
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public async Task SearchSheetsAsync_SolrResponse_ParsesSingleAndMultiValuedFields()
  {
    Guid id = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$"""{"response":{"numFound":7,"docs":[{"id":"{{{id}}}","root_id":["{{{id}}}"],"sequence_number":[0],"doc_number":[10423]}]}}""");
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync("text", Tokens, 0, 20, TestContext.Current.CancellationToken);

    Assert.Equal(7, result.Total);
    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Equal(new Identity(id), hit.SheetId);
    Assert.Equal(new Identity(id), hit.RootId);
    Assert.Equal(0, hit.SequenceNumber);
    Assert.Equal(10423, hit.DocumentNumber);
  }

  [Fact]
  public async Task SearchSheetsAsync_Query_SendsEscapedPageTextOnlyQueryWithTypeAndRootJoinAccessFilter()
  {
    RecordingHttpMessageHandler handler = new("""{"response":{"numFound":0,"docs":[]}}""");
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync("a:b", ["user_1", "role_admin"], 0, 20, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("/solr/scrinium/select", uri.AbsolutePath);
    string query = Uri.UnescapeDataString(uri.Query);
    Assert.Contains("q=page_text:(a\\:b)&", query, StringComparison.Ordinal);
    Assert.DoesNotContain("name:", query, StringComparison.Ordinal);
    Assert.DoesNotContain("_text_", query, StringComparison.Ordinal);
    Assert.Contains("fq=doc_type:sheet", query, StringComparison.Ordinal);
    Assert.Contains("fq={!join from=id to=root_id}allowed_access_tokens:(\"user_1\" OR \"role_admin\")", query, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_OffsetAndLimit_SendsStartRowsStableSortAndFieldList()
  {
    RecordingHttpMessageHandler handler = new("""{"response":{"numFound":0,"docs":[]}}""");
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync("invoice", Tokens, 40, 10, TestContext.Current.CancellationToken);

    string query = Uri.UnescapeDataString(handler.Requests[0].Uri.Query);
    Assert.Contains("&start=40&", query, StringComparison.Ordinal);
    Assert.Contains("&rows=10&", query, StringComparison.Ordinal);
    Assert.Contains("&sort=score desc,root_id asc,sequence_number asc&", query, StringComparison.Ordinal);
    Assert.EndsWith("&fl=id,root_id,sequence_number,doc_number", query, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_OnlyRootHits_UsesTheirOwnNumbersWithoutALookup()
  {
    Guid rootA = Guid.NewGuid();
    Guid rootB = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$"""{"response":{"numFound":2,"docs":[{"id":"{{{rootA}}}","root_id":"{{{rootA}}}","sequence_number":0,"doc_number":1},{"id":"{{{rootB}}}","root_id":"{{{rootB}}}","sequence_number":0,"doc_number":2}]}}""");
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync("x", Tokens, 0, 20, TestContext.Current.CancellationToken);

    Assert.Single(handler.Requests);
    Assert.Equal([1L, 2L], result.Hits.Select(h => h.DocumentNumber));
  }

  [Fact]
  public async Task SearchSheetsAsync_ChildHits_LooksUpEachRootNumberOnceInOneRequest()
  {
    Guid rootA = Guid.NewGuid();
    Guid rootB = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue($$$"""{"response":{"numFound":3,"docs":[{"id":"{{{Guid.NewGuid()}}}","root_id":"{{{rootA}}}","sequence_number":1},{"id":"{{{Guid.NewGuid()}}}","root_id":"{{{rootA}}}","sequence_number":2},{"id":"{{{Guid.NewGuid()}}}","root_id":"{{{rootB}}}","sequence_number":1}]}}""");
    handler.ResponseBodies.Enqueue($$$"""{"response":{"numFound":2,"docs":[{"id":"{{{rootA}}}","doc_number":10423},{"id":"{{{rootB}}}","doc_number":77}]}}""");
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync(string.Empty, Tokens, 0, 20, TestContext.Current.CancellationToken);

    Assert.Equal(3, result.Total);
    Assert.Equal([10423L, 10423L, 77L], result.Hits.Select(h => h.DocumentNumber));
    Assert.Equal(2, handler.Requests.Count);
    string lookup = Uri.UnescapeDataString(handler.Requests[1].Uri.Query);
    Assert.Contains($"q=id:(\"{rootA}\" OR \"{rootB}\")", lookup, StringComparison.Ordinal);
    Assert.Contains("&rows=2&", lookup, StringComparison.Ordinal);
    Assert.EndsWith("&fl=id,doc_number", lookup, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_RootMissingFromIndex_LeavesDocumentNumberNull()
  {
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue($$$"""{"response":{"numFound":1,"docs":[{"id":"{{{Guid.NewGuid()}}}","root_id":"{{{Guid.NewGuid()}}}","sequence_number":1}]}}""");
    handler.ResponseBodies.Enqueue("""{"response":{"numFound":0,"docs":[]}}""");
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync(string.Empty, Tokens, 0, 20, TestContext.Current.CancellationToken);

    Assert.Null(Assert.Single(result.Hits).DocumentNumber);
  }

  [Fact]
  public async Task SearchSheetsAsync_NoTokens_ReturnsEmptyWithoutCallingSolr()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync("text", [], 0, 20, TestContext.Current.CancellationToken);

    Assert.Equal(0, result.Total);
    Assert.Empty(result.Hits);
    Assert.Empty(handler.Requests);
  }

  [Theory]
  [InlineData(-1, 20)]
  [InlineData(0, 0)]
  [InlineData(0, -5)]
  public async Task SearchSheetsAsync_InvalidOffsetOrLimit_ThrowsArgumentOutOfRangeException(int offset, int limit)
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);

    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SearchSheetsAsync("x", Tokens, offset, limit, TestContext.Current.CancellationToken));
    Assert.Empty(handler.Requests);
  }

  [Fact]
  public async Task SearchSheetsAsync_SolrError_ThrowsHttpRequestException()
  {
    SolrSearchService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.BadRequest));

    await Assert.ThrowsAsync<HttpRequestException>(() => service.SearchSheetsAsync("x", Tokens, 0, 20, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IndexSheetAsync_Root_PostsOwnFieldsWithTokensDocNumberAndOwnIdAsRootId()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Sheet root = Sheet.CreateRoot(Identity.New(), 10423, Identity.New(), 0, UploadedAt, "alice");
    root.SetAllowedAccessTokens(["user_1"]);

    await service.IndexSheetAsync(root, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Post, method);
    Assert.Equal("http://solr.test/solr/scrinium/update?commit=true", uri.ToString());
    using (JsonDocument json = JsonDocument.Parse(body!)) // Body is always set for POST.
    {
      JsonElement doc = Assert.Single(json.RootElement.EnumerateArray());
      Assert.Equal(root.Id.Value.ToString(), doc.GetProperty("id").GetString());
      Assert.Equal("sheet", doc.GetProperty("doc_type").GetString());
      Assert.Equal(root.Id.Value.ToString(), doc.GetProperty("root_id").GetString());
      Assert.True(doc.GetProperty("is_root").GetBoolean());
      Assert.Equal(10423, doc.GetProperty("doc_number").GetInt64());
      Assert.False(doc.TryGetProperty("name", out _));
      Assert.False(doc.TryGetProperty("uploaded_at", out _));
      Assert.False(doc.TryGetProperty("uploaded_by", out _));
      Assert.Equal("user_1", Assert.Single(doc.GetProperty("allowed_access_tokens").EnumerateArray()).GetString());
    }
  }

  [Fact]
  public async Task IndexSheetAsync_Child_PostsOwnFieldsWithRootIdAndNoTokensNameOrDocNumber()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Identity sourceFileId = Identity.New();
    Sheet root = Sheet.CreateRoot(Identity.New(), 10423, sourceFileId, 0, UploadedAt, "alice");
    Sheet child = Sheet.CreateChild(Identity.New(), root, 2, sourceFileId, 2, UploadedAt, "alice");

    await service.IndexSheetAsync(child, TestContext.Current.CancellationToken);

    using (JsonDocument json = JsonDocument.Parse(handler.Requests[0].Body!)) // Body is always set for POST.
    {
      JsonElement doc = Assert.Single(json.RootElement.EnumerateArray());
      Assert.Equal(root.Id.Value.ToString(), doc.GetProperty("root_id").GetString());
      Assert.False(doc.GetProperty("is_root").GetBoolean());
      Assert.Equal(2, doc.GetProperty("sequence_number").GetInt32());
      Assert.Equal(sourceFileId.Value.ToString(), doc.GetProperty("source_file_id").GetString());
      Assert.Equal(2, doc.GetProperty("source_index").GetInt32());
      Assert.False(doc.TryGetProperty("allowed_access_tokens", out _));
      Assert.False(doc.TryGetProperty("name", out _));
      Assert.False(doc.TryGetProperty("doc_number", out _));
    }
  }

  [Fact]
  public async Task SearchSheetsAsync_SeveralWords_PageTextMustMatchEveryWord()
  {
    RecordingHttpMessageHandler handler = new("""{"response":{"numFound":0,"docs":[]}}""");
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync("acme invoice", Tokens, 0, 20, TestContext.Current.CancellationToken);

    string query = Uri.UnescapeDataString(handler.Requests[0].Uri.Query);
    Assert.Contains("q=page_text:(acme AND invoice)&", query, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(true, "Invoice total 42")]
  [InlineData(true, "")]
  [InlineData(false, "Invoice total 42")]
  [InlineData(false, "")]
  public async Task IndexSheetAsync_SheetWithPageText_PostsPageText(bool isRoot, string text)
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Sheet sheet = CreateSheet(isRoot);
    sheet.SetPageText(text);

    await service.IndexSheetAsync(sheet, TestContext.Current.CancellationToken);

    using (JsonDocument json = JsonDocument.Parse(handler.Requests[0].Body!)) // Body is always set for POST.
    {
      JsonElement doc = Assert.Single(json.RootElement.EnumerateArray());
      Assert.Equal(text, doc.GetProperty("page_text").GetString());
    }
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task IndexSheetAsync_SheetWithoutPageText_PostsNoPageText(bool isRoot)
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);

    await service.IndexSheetAsync(CreateSheet(isRoot), TestContext.Current.CancellationToken);

    using (JsonDocument json = JsonDocument.Parse(handler.Requests[0].Body!)) // Body is always set for POST.
    {
      JsonElement doc = Assert.Single(json.RootElement.EnumerateArray());
      Assert.False(doc.TryGetProperty("page_text", out _));
    }
  }

  [Fact]
  public async Task RemoveSheetAsync_SheetId_PostsDeleteByIdCommand()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Identity id = Identity.New();

    await service.RemoveSheetAsync(id, TestContext.Current.CancellationToken);

    Assert.Equal($"{{\"delete\":{{\"id\":\"{id.Value}\"}}}}", handler.Requests[0].Body);
  }

  private static Sheet CreateSheet(bool isRoot)
  {
    Identity sourceFileId = Identity.New();
    Sheet root = Sheet.CreateRoot(Identity.New(), 1, sourceFileId, 0, UploadedAt, "alice");
    return isRoot ? root : Sheet.CreateChild(Identity.New(), root, 1, sourceFileId, 1, UploadedAt, "alice");
  }

  private static SolrSearchService CreateService(RecordingHttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = SolrCore });
}