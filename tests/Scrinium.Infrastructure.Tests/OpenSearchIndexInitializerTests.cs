using System.Net;
using System.Text.Json.Nodes;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchIndexInitializerTests
{
  private static readonly Uri Node = new("http://opensearch.test/");

  [Fact]
  public async Task EnsureSchemaAsync_NoIndex_CreatesItWithTheMapping()
  {
    StatusHandler handler = new((HttpStatusCode.NotFound, "{}"), (HttpStatusCode.OK, """{"acknowledged":true}"""));

    await CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["GET scrinium/_mapping", "PUT scrinium"], handler.Requests.Select(r => r.Line));
    JsonNode body = JsonNode.Parse(handler.Requests[1].Body!)!; // PUT has a body.
    Assert.Equal("strict", body["mappings"]?["dynamic"]?.GetValue<string>());
  }

  [Fact]
  public async Task EnsureSchemaAsync_IndexHasEveryField_SendsNothingMore()
  {
    StatusHandler handler = new((HttpStatusCode.OK, MappingResponse(OpenSearchMapping.BuildMappings())));

    await CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["GET scrinium/_mapping"], handler.Requests.Select(r => r.Line));
  }

  [Fact]
  public async Task EnsureSchemaAsync_IndexLacksFields_PutsOnlyTheMissingOnes()
  {
    JsonObject mappings = OpenSearchMapping.BuildMappings();
    JsonObject properties = mappings["properties"]!.AsObject(); // Set by BuildMappings.
    properties.Remove(SolrQuery.SheetAccessTokensField);
    StatusHandler handler = new((HttpStatusCode.OK, MappingResponse(mappings)), (HttpStatusCode.OK, """{"acknowledged":true}"""));

    await CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["GET scrinium/_mapping", "PUT scrinium/_mapping"], handler.Requests.Select(r => r.Line));
    Assert.Equal("""{"properties":{"access_tokens":{"type":"keyword"}}}""", handler.Requests[1].Body);
  }

  [Fact]
  public async Task EnsureSchemaAsync_FieldWithAnotherType_ThrowsInvalidOperationException()
  {
    JsonObject mappings = OpenSearchMapping.BuildMappings();
    mappings["properties"]![SolrQuery.BundleIdField] = new JsonObject { ["type"] = "text" }; // Set by BuildMappings.
    StatusHandler handler = new((HttpStatusCode.OK, MappingResponse(mappings)));

    InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
      () => CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken));

    Assert.Contains("bundle_id", ex.Message, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(HttpStatusCode.OK)]
  [InlineData(HttpStatusCode.NotFound)]
  public async Task ResetAsync_ExistingOrMissingIndex_DeletesThenCreates(HttpStatusCode deleteStatus)
  {
    StatusHandler handler = new((deleteStatus, "{}"), (HttpStatusCode.OK, """{"acknowledged":true}"""));

    await new OpenSearchIndexInitializer(new HttpClient(handler) { BaseAddress = Node }, "scrinium", shards: 2, replicas: 1, refreshInterval: "-1")
      .ResetAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["DELETE scrinium", "PUT scrinium"], handler.Requests.Select(r => r.Line));
    JsonNode? index = JsonNode.Parse(handler.Requests[1].Body!)?["settings"]?["index"]; // PUT has a body.
    Assert.Equal("2", index?["number_of_shards"]?.GetValue<string>());
    Assert.Equal("1", index?["number_of_replicas"]?.GetValue<string>());
    Assert.Equal("-1", index?["refresh_interval"]?.GetValue<string>());
  }

  [Fact]
  public async Task ResetAsync_CreateRefused_ThrowsHttpRequestExceptionWithOpenSearchsReason()
  {
    StatusHandler handler = new((HttpStatusCode.OK, "{}"), (HttpStatusCode.BadRequest, """{"error":"resource_already_exists_exception"}"""));

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => CreateInitializer(handler).ResetAsync(TestContext.Current.CancellationToken));

    Assert.Contains("resource_already_exists_exception", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task ResetAsync_DeleteFails_ThrowsHttpRequestException()
  {
    StatusHandler handler = new((HttpStatusCode.InternalServerError, "{}"));

    await Assert.ThrowsAsync<HttpRequestException>(() => CreateInitializer(handler).ResetAsync(TestContext.Current.CancellationToken));
  }

  private static OpenSearchIndexInitializer CreateInitializer(StatusHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Node }, "scrinium");

  private static string MappingResponse(JsonObject mappings) =>
    new JsonObject { ["scrinium"] = new JsonObject { ["mappings"] = mappings } }.ToJsonString();

  /// <summary>Answers each request with the next status and body; records method, path and body.</summary>
  private sealed class StatusHandler(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
  {
    private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new(responses);

    public List<(string Line, string? Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
      Requests.Add((request.Method + " " + request.RequestUri!.AbsolutePath.TrimStart('/'), body)); // RequestUri is always set by HttpClient.
      (HttpStatusCode status, string responseBody) = _responses.Dequeue();
      return new HttpResponseMessage(status) { Content = new StringContent(responseBody) };
    }
  }
}