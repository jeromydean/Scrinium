using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// POC-5 slice 5: bulk tag and type changes, and creating a tag from a picker.
public sealed class ScriniumApiClientBulkTests
{
  private static readonly Uri Api = new("http://api.test/");
  private static readonly Guid First = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid Second = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c2");
  private static readonly Guid TagId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1");
  private static readonly Guid TypeId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000b1");

  private const string TagJson = """{"id":"0198a3b4-0000-7000-8000-0000000000a1","name":"Intake","color":"teal","description":null,"archived":false}""";

  [Fact]
  public async Task ChangeTagsAsync_Mixed_PostsTheIdsAndReadsEachOutcome()
  {
    RecordingHandler handler = new(HttpStatusCode.OK, """
      {"results":[
        {"bundleId":"0198a3b4-0000-7000-8000-0000000000c1","outcome":"changed","added":["0198a3b4-0000-7000-8000-0000000000a1"],"removed":[],"reason":null},
        {"bundleId":"0198a3b4-0000-7000-8000-0000000000c2","outcome":"forbidden","added":[],"removed":[],"reason":"You need Write on this document"}]}
      """);

    IReadOnlyList<BulkTagsResult> results = await Client(handler).ChangeTagsAsync([First, Second], [TagId], [], TestContext.Current.CancellationToken);

    Assert.Equal(HttpMethod.Post, handler.Method);
    Assert.Equal("/api/bundles/tags", handler.Path);
    JsonObject body = Assert.IsType<JsonObject>(JsonNode.Parse(handler.Body ?? "{}"));
    Assert.Equal([First.ToString(), Second.ToString()], Strings(body["bundleIds"]));
    Assert.Equal([TagId.ToString()], Strings(body["add"]));
    Assert.IsType<JsonArray>(body["remove"]);
    Assert.Empty(Strings(body["remove"]));
    Assert.Equal(2, results.Count);
    Assert.Equal((First, BulkOutcome.Changed), (results[0].BundleId, results[0].Outcome));
    Assert.Equal([TagId], results[0].Added);
    Assert.Equal((BulkOutcome.Forbidden, "You need Write on this document"), (results[1].Outcome, results[1].Reason));
  }

  [Theory]
  [InlineData("unchanged", BulkOutcome.Unchanged)]
  [InlineData("notFound", BulkOutcome.NotFound)]
  public async Task SetDocumentTypeAsync_Answer_PostsTheTypeAndReadsThePreviousOne(string outcome, BulkOutcome expected)
  {
    JsonObject answer = new()
    {
      ["results"] = new JsonArray(new JsonObject
      {
        ["bundleId"] = First.ToString(),
        ["outcome"] = outcome,
        ["previousDocumentTypeId"] = TypeId.ToString(),
        ["reason"] = null,
      }),
    };
    RecordingHandler handler = new(HttpStatusCode.OK, answer.ToJsonString());

    IReadOnlyList<BulkTypeResult> results = await Client(handler).SetDocumentTypeAsync([First], TypeId, TestContext.Current.CancellationToken);

    Assert.Equal("/api/bundles/document-type", handler.Path);
    JsonObject body = Assert.IsType<JsonObject>(JsonNode.Parse(handler.Body ?? "{}"));
    Assert.Equal(TypeId.ToString(), (string?)body["documentTypeId"]);
    BulkTypeResult result = Assert.Single(results);
    Assert.Equal((expected, (Guid?)TypeId), (result.Outcome, result.PreviousDocumentTypeId));
  }

  [Fact]
  public async Task SetDocumentTypeAsync_NoType_SendsNull()
  {
    RecordingHandler handler = new(HttpStatusCode.OK, """{"results":[]}""");

    await Client(handler).SetDocumentTypeAsync([First], null, TestContext.Current.CancellationToken);

    JsonObject body = Assert.IsType<JsonObject>(JsonNode.Parse(handler.Body ?? "{}"));
    Assert.True(body.ContainsKey("documentTypeId"));
    Assert.Null(body["documentTypeId"]);
  }

  [Fact]
  public async Task ChangeTagsAsync_UnknownOutcome_ThrowsScriniumApiException()
  {
    RecordingHandler handler = new(HttpStatusCode.OK, """{"results":[{"bundleId":"0198a3b4-0000-7000-8000-0000000000c1","outcome":"exploded"}]}""");

    await Assert.ThrowsAsync<ScriniumApiException>(() => Client(handler).ChangeTagsAsync([First], [TagId], [], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ChangeTagsAsync_BadRequest_ThrowsWithTheServersReason()
  {
    RecordingHandler handler = new(HttpStatusCode.BadRequest, """{"title":"Bad request","detail":"Send 1 to 100 bundleIds."}""");

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => Client(handler).ChangeTagsAsync([], [TagId], [], TestContext.Current.CancellationToken));

    Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
  }

  [Fact]
  public async Task CreateTagAsync_Created_PostsNameAndColourAndReturnsTheNewTag()
  {
    RecordingHandler handler = new(HttpStatusCode.Created, TagJson);

    TagCreated created = await Client(handler).CreateTagAsync("Intake", "teal", TestContext.Current.CancellationToken);

    Assert.Equal(("/api/tags", HttpMethod.Post), (handler.Path, handler.Method));
    JsonObject body = Assert.IsType<JsonObject>(JsonNode.Parse(handler.Body ?? "{}"));
    Assert.Equal(("Intake", "teal"), ((string?)body["name"], (string?)body["color"]));
    Assert.False(created.AlreadyExisted);
    Assert.Equal(new TagSummary(TagId, "Intake", "teal", null, false), created.Tag);
  }

  [Fact]
  public async Task CreateTagAsync_Conflict_ReturnsTheExistingTag()
  {
    RecordingHandler handler = new(HttpStatusCode.Conflict, TagJson.Replace("false", "true", StringComparison.Ordinal));

    TagCreated created = await Client(handler).CreateTagAsync("intake", "blue", TestContext.Current.CancellationToken);

    Assert.True(created.AlreadyExisted);
    Assert.True(created.Tag.Archived);
  }

  [Fact]
  public async Task CreateTagAsync_Forbidden_ThrowsScriniumApiException()
  {
    RecordingHandler handler = new(HttpStatusCode.Forbidden, """{"title":"Forbidden"}""");

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => Client(handler).CreateTagAsync("Intake", "teal", TestContext.Current.CancellationToken));

    Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
  }

  private static List<string?> Strings(JsonNode? node) => node is JsonArray array ? array.Select(n => (string?)n).ToList() : [];

  private static ScriniumApiClient Client(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, new FakeTimeProvider());

  // Records the last request's method, path and body; answers with a fixed status and body.
  private sealed class RecordingHandler(HttpStatusCode status, string responseBody) : HttpMessageHandler
  {
    public HttpMethod? Method { get; private set; }

    public string? Path { get; private set; }

    public string? Body { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      Method = request.Method;
      Path = request.RequestUri?.AbsolutePath;
      Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
      return new HttpResponseMessage(status) { Content = new StringContent(responseBody, System.Text.Encoding.UTF8, "application/json") };
    }
  }
}