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
  public async Task SearchBundlesAsync_SolrResponse_ParsesDocsUnderResponse()
  {
    Guid id = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$"""{"response":{"docs":[{"id":"{{{id}}}","name":["Invoices"]}]}}""");
    SolrSearchService service = CreateService(handler);

    List<Bundle> bundles = (await service.SearchBundlesAsync("invoices", Tokens)).ToList();

    Bundle bundle = Assert.Single(bundles);
    Assert.Equal(new Identity(id), bundle.Id);
    Assert.Equal("Invoices", bundle.Name);
  }

  [Fact]
  public async Task SearchBundlesAsync_Query_SendsEscapedQueryWithTypeAndAccessFilters()
  {
    RecordingHttpMessageHandler handler = new("""{"response":{"docs":[]}}""");
    SolrSearchService service = CreateService(handler);

    await service.SearchBundlesAsync("a:b", ["user_1", "role_admin"]);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("/solr/scrinium/select", uri.AbsolutePath);
    string query = Uri.UnescapeDataString(uri.Query);
    Assert.Contains("q=name:(a\\:b)", query, StringComparison.Ordinal);
    Assert.Contains("fq=doc_type:bundle", query, StringComparison.Ordinal);
    Assert.Contains("fq=allowed_access_tokens:(\"user_1\" OR \"role_admin\")", query, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_SolrResponse_ParsesSingleAndMultiValuedFields()
  {
    Guid id = Guid.NewGuid();
    Guid bundleId = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$"""{"response":{"docs":[{"id":"{{{id}}}","bundle_id":["{{{bundleId}}}"],"sequence_number":[3],"size_bytes":42,"blob_key":["k"]}]}}""");
    SolrSearchService service = CreateService(handler);

    Sheet sheet = Assert.Single(await service.SearchSheetsAsync("text", Tokens));

    Assert.Equal(new Identity(id), sheet.Id);
    Assert.Equal(new Identity(bundleId), sheet.BundleId);
    Assert.Equal(3, sheet.SequenceNumber);
    Assert.Equal(42, sheet.SizeBytes);
    Assert.Equal("k", sheet.BlobKey);
    Assert.Contains("fq=doc_type:sheet", Uri.UnescapeDataString(handler.Requests[0].Uri.Query), StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_NoTokens_ReturnsEmptyWithoutCallingSolr()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);

    IEnumerable<Sheet> sheets = await service.SearchSheetsAsync("text", []);

    Assert.Empty(sheets);
    Assert.Empty(handler.Requests);
  }

  [Fact]
  public async Task SearchBundlesAsync_SolrError_ThrowsHttpRequestException()
  {
    SolrSearchService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.BadRequest));

    await Assert.ThrowsAsync<HttpRequestException>(() => service.SearchBundlesAsync("x", Tokens));
  }

  [Fact]
  public async Task IndexBundleAsync_Bundle_PostsJsonArrayWithTokensToCoreUpdate()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Bundle bundle = new(Identity.New(), "Name");
    bundle.SetAllowedAccessTokens(["user_1"]);

    await service.IndexBundleAsync(bundle);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Post, method);
    Assert.Equal("http://solr.test/solr/scrinium/update?commit=true", uri.ToString());
    using (JsonDocument json = JsonDocument.Parse(body!)) // Body is always set for POST.
    {
      JsonElement doc = Assert.Single(json.RootElement.EnumerateArray());
      Assert.Equal(bundle.Id.Value.ToString(), doc.GetProperty("id").GetString());
      Assert.Equal("bundle", doc.GetProperty("doc_type").GetString());
      Assert.Equal("user_1", Assert.Single(doc.GetProperty("allowed_access_tokens").EnumerateArray()).GetString());
    }
  }

  [Fact]
  public async Task IndexSheetAsync_Sheet_PostsJsonArrayWithSheetDocType()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Sheet sheet = new(Identity.New(), Identity.New(), 1, 10);

    await service.IndexSheetAsync(sheet);

    using (JsonDocument json = JsonDocument.Parse(handler.Requests[0].Body!)) // Body is always set for POST.
    {
      JsonElement doc = Assert.Single(json.RootElement.EnumerateArray());
      Assert.Equal("sheet", doc.GetProperty("doc_type").GetString());
      Assert.Equal(sheet.BundleId.Value.ToString(), doc.GetProperty("bundle_id").GetString());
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