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

  [Fact]
  public async Task SearchSheetsAsync_SolrResponse_ParsesSingleAndMultiValuedFields()
  {
    Guid id = Guid.NewGuid();
    Guid rootId = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$"""{"response":{"docs":[{"id":"{{{id}}}","root_id":["{{{rootId}}}"],"sequence_number":[3]}]}}""");
    SolrSearchService service = CreateService(handler);

    SheetSearchHit hit = Assert.Single(await service.SearchSheetsAsync("text", Tokens));

    Assert.Equal(new Identity(id), hit.SheetId);
    Assert.Equal(new Identity(rootId), hit.RootId);
    Assert.Equal(3, hit.SequenceNumber);
  }

  [Fact]
  public async Task SearchSheetsAsync_Query_SendsEscapedQueryWithTypeAndRootJoinAccessFilter()
  {
    RecordingHttpMessageHandler handler = new("""{"response":{"docs":[]}}""");
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync("a:b", ["user_1", "role_admin"]);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("/solr/scrinium/select", uri.AbsolutePath);
    string query = Uri.UnescapeDataString(uri.Query);
    Assert.Contains("q=_text_:(a\\:b)", query, StringComparison.Ordinal);
    Assert.Contains("fq=doc_type:sheet", query, StringComparison.Ordinal);
    Assert.Contains("fq={!join from=id to=root_id}allowed_access_tokens:(\"user_1\" OR \"role_admin\")", query, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_NoTokens_ReturnsEmptyWithoutCallingSolr()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);

    IReadOnlyList<SheetSearchHit> hits = await service.SearchSheetsAsync("text", []);

    Assert.Empty(hits);
    Assert.Empty(handler.Requests);
  }

  [Fact]
  public async Task SearchSheetsAsync_SolrError_ThrowsHttpRequestException()
  {
    SolrSearchService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.BadRequest));

    await Assert.ThrowsAsync<HttpRequestException>(() => service.SearchSheetsAsync("x", Tokens));
  }

  [Fact]
  public async Task IndexSheetAsync_Root_PostsOwnFieldsWithTokensAndOwnIdAsRootId()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Sheet root = Sheet.CreateRoot(Identity.New(), "Invoices", Identity.New(), 0);
    root.SetAllowedAccessTokens(["user_1"]);

    await service.IndexSheetAsync(root);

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
      Assert.Equal("Invoices", doc.GetProperty("name").GetString());
      Assert.Equal("user_1", Assert.Single(doc.GetProperty("allowed_access_tokens").EnumerateArray()).GetString());
    }
  }

  [Fact]
  public async Task IndexSheetAsync_Child_PostsOwnFieldsWithRootIdAndNoTokens()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Identity sourceFileId = Identity.New();
    Sheet root = Sheet.CreateRoot(Identity.New(), "Invoices", sourceFileId, 0);
    Sheet child = Sheet.CreateChild(Identity.New(), root, 2, sourceFileId, 2);

    await service.IndexSheetAsync(child);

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
    }
  }

  [Fact]
  public async Task RemoveSheetAsync_SheetId_PostsDeleteByIdCommand()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Identity id = Identity.New();

    await service.RemoveSheetAsync(id);

    Assert.Equal($"{{\"delete\":{{\"id\":\"{id.Value}\"}}}}", handler.Requests[0].Body);
  }

  private static SolrSearchService CreateService(RecordingHttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = SolrCore });
}