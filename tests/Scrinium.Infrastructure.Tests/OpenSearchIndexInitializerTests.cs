using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchIndexInitializerTests
{
  private const string Live = "scrinium-20261201080000";
  private static readonly Uri Node = new("http://opensearch.test/");
  private static readonly string AliasResponse = new JsonObject { [Live] = new JsonObject { ["aliases"] = new JsonObject { ["scrinium"] = new JsonObject() } } }.ToJsonString();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 9, 30, 15, TimeSpan.Zero));

  [Fact]
  public async Task EnsureSchemaAsync_NoAliasNoIndex_CreatesTheFirstConcreteIndexWithTheAliasInOneRequest()
  {
    StatusHandler handler = new((HttpStatusCode.NotFound, "{}"), (HttpStatusCode.NotFound, string.Empty), (HttpStatusCode.OK, """{"acknowledged":true}"""));

    await CreateInitializer(handler, shards: 2, replicas: 1).EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["GET _alias/scrinium", "HEAD scrinium", "PUT scrinium-20261223093015"], handler.Requests.Select(r => r.Line));
    JsonNode body = JsonNode.Parse(handler.Requests[2].Body!)!; // PUT has a body.
    Assert.Equal("strict", body["mappings"]?["dynamic"]?.GetValue<string>());
    Assert.NotNull(body["aliases"]?["scrinium"]);
    Assert.Equal("2", body["settings"]?["index"]?["number_of_shards"]?.GetValue<string>());
    Assert.Equal("1", body["settings"]?["index"]?["number_of_replicas"]?.GetValue<string>());
  }

  [Fact]
  public async Task EnsureSchemaAsync_ConcreteIndexHasTheAliasName_ThrowsInvalidOperationExceptionSayingResetTheDevStack()
  {
    StatusHandler handler = new((HttpStatusCode.NotFound, "{}"), (HttpStatusCode.OK, string.Empty));

    InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
      () => CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken));

    Assert.Contains("Reset the dev stack", ex.Message, StringComparison.Ordinal);
    Assert.Equal(2, handler.Requests.Count);
  }

  [Fact]
  public async Task EnsureSchemaAsync_LiveIndexHasEveryField_ReadsItsMappingAndSendsNothingMore()
  {
    StatusHandler handler = new((HttpStatusCode.OK, AliasResponse), (HttpStatusCode.OK, MappingResponse(OpenSearchMapping.BuildMappings())));

    await CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["GET _alias/scrinium", "GET " + Live + "/_mapping"], handler.Requests.Select(r => r.Line));
  }

  [Fact]
  public async Task EnsureSchemaAsync_LiveIndexLacksFields_PutsOnlyTheMissingOnesOnTheConcreteIndex()
  {
    JsonObject mappings = OpenSearchMapping.BuildMappings();
    JsonObject properties = mappings["properties"]!.AsObject(); // Set by BuildMappings.
    properties.Remove(OpenSearchFields.AccessTokensField);
    StatusHandler handler = new((HttpStatusCode.OK, AliasResponse), (HttpStatusCode.OK, MappingResponse(mappings)), (HttpStatusCode.OK, """{"acknowledged":true}"""));

    await CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["GET _alias/scrinium", "GET " + Live + "/_mapping", "PUT " + Live + "/_mapping"], handler.Requests.Select(r => r.Line));
    Assert.Equal("""{"properties":{"access_tokens":{"type":"keyword"}}}""", handler.Requests[2].Body);
  }

  [Fact]
  public async Task EnsureSchemaAsync_FieldWithAnotherType_ThrowsSearchMappingOutOfDateExceptionNamingTheField()
  {
    JsonObject mappings = OpenSearchMapping.BuildMappings();
    mappings["properties"]![OpenSearchFields.BundleIdField] = new JsonObject { ["type"] = "text" }; // Set by BuildMappings.
    StatusHandler handler = new((HttpStatusCode.OK, AliasResponse), (HttpStatusCode.OK, MappingResponse(mappings)));

    SearchMappingOutOfDateException ex = await Assert.ThrowsAsync<SearchMappingOutOfDateException>(
      () => CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken));

    Assert.Equal("bundle_id", ex.Field);
    Assert.Contains("Rebuild the search index", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task EnsureSchemaAsync_CreateRefused_ThrowsHttpRequestExceptionWithOpenSearchsReason()
  {
    StatusHandler handler = new((HttpStatusCode.NotFound, "{}"), (HttpStatusCode.NotFound, string.Empty), (HttpStatusCode.BadRequest, """{"error":"resource_already_exists_exception"}"""));

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken));

    Assert.Contains("resource_already_exists_exception", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task EnsureSchemaAsync_AliasLookupFails_ThrowsHttpRequestException()
  {
    StatusHandler handler = new((HttpStatusCode.InternalServerError, "{}"));

    await Assert.ThrowsAsync<HttpRequestException>(() => CreateInitializer(handler).EnsureSchemaAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => new OpenSearchIndexInitializer(new HttpClient(), "scrinium", null!));
  }

  private OpenSearchIndexInitializer CreateInitializer(StatusHandler handler, int shards = 1, int replicas = 0) =>
    new(new HttpClient(handler) { BaseAddress = Node }, "scrinium", _time, shards, replicas);

  private static string MappingResponse(JsonObject mappings) =>
    new JsonObject { [Live] = new JsonObject { ["mappings"] = mappings } }.ToJsonString();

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