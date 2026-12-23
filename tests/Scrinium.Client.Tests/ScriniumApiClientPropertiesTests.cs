using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// POC-5 slice 4: saving a document's title, type and tags.
public sealed class ScriniumApiClientPropertiesTests
{
  private static readonly Uri Api = new("http://api.test/");
  private static readonly Guid BundleId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid TagId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1");
  private static readonly Guid TypeId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000b1");

  private const string PropertiesJson = """
    {"propertiesVersion":5,"title":"Lease","documentType":{"id":"0198a3b4-0000-7000-8000-0000000000b1","name":"Contract","archived":false},
     "propertiesChangedAt":"2026-12-23T14:05:00Z","propertiesChangedBy":"Jordan Lee"}
    """;

  [Fact]
  public async Task UpdateBundlePropertiesAsync_Title_SendsOnlyTheTitleWithIfMatch()
  {
    HeaderRecordingHandler handler = new(HttpStatusCode.OK, PropertiesJson);

    BundlePropertiesSave save = await Client(handler).UpdateBundlePropertiesAsync(BundleId, 4, BundlePropertiesChange.ForTitle("Lease"), TestContext.Current.CancellationToken);

    Assert.False(save.IsConflict);
    Assert.Equal(5, save.Properties.PropertiesVersion);
    Assert.Equal(new BundleDocumentType(TypeId, "Contract", false), save.Properties.DocumentType);
    Assert.Equal(HttpMethod.Patch, handler.Method);
    Assert.Equal("/api/bundles/0198a3b4-0000-7000-8000-0000000000c1/properties", handler.Path);
    Assert.Equal("4", handler.IfMatch?.Trim('"'));
    JsonObject body = Assert.IsType<JsonObject>(JsonNode.Parse(handler.Body ?? "{}"));
    Assert.Equal(["title"], body.Select(p => p.Key));
    Assert.Equal("Lease", (string?)body["title"]);
  }

  [Fact]
  public async Task UpdateBundlePropertiesAsync_ClearType_SendsTheTypeAsNull()
  {
    HeaderRecordingHandler handler = new(HttpStatusCode.OK, PropertiesJson);

    await Client(handler).UpdateBundlePropertiesAsync(BundleId, 4, BundlePropertiesChange.ForDocumentType(null), TestContext.Current.CancellationToken);

    JsonObject body = Assert.IsType<JsonObject>(JsonNode.Parse(handler.Body ?? "{}"));
    Assert.Equal(["documentTypeId"], body.Select(p => p.Key));
    Assert.Null(body["documentTypeId"]);
  }

  [Fact]
  public async Task UpdateBundlePropertiesAsync_Stale_ReturnsTheCurrentValuesAsAConflict()
  {
    HeaderRecordingHandler handler = new(HttpStatusCode.PreconditionFailed, PropertiesJson);

    BundlePropertiesSave save = await Client(handler).UpdateBundlePropertiesAsync(BundleId, 4, BundlePropertiesChange.ForTitle("Mine"), TestContext.Current.CancellationToken);

    Assert.True(save.IsConflict);
    Assert.Equal(("Lease", "Jordan Lee"), (save.Properties.Title, save.Properties.PropertiesChangedBy));
  }

  [Theory]
  [InlineData(HttpStatusCode.NotFound)]
  [InlineData(HttpStatusCode.Forbidden)]
  [InlineData(HttpStatusCode.BadRequest)]
  public async Task UpdateBundlePropertiesAsync_Refused_ThrowsWithTheStatus(HttpStatusCode status)
  {
    HeaderRecordingHandler handler = new(status, """{"detail":"Bad title."}""");

    ScriniumApiException error = await Assert.ThrowsAsync<ScriniumApiException>(
      () => Client(handler).UpdateBundlePropertiesAsync(BundleId, 4, BundlePropertiesChange.ForTitle("x"), TestContext.Current.CancellationToken));

    Assert.Equal(status, error.StatusCode);
  }

  [Fact]
  public async Task AddAndRemoveBundleTagAsync_PutAndDeleteTheTagsPath()
  {
    HeaderRecordingHandler handler = new(HttpStatusCode.NoContent, string.Empty);
    ScriniumApiClient client = Client(handler);

    await client.AddBundleTagAsync(BundleId, TagId, TestContext.Current.CancellationToken);
    Assert.Equal((HttpMethod.Put, "/api/bundles/0198a3b4-0000-7000-8000-0000000000c1/tags/0198a3b4-0000-7000-8000-0000000000a1"), (handler.Method, handler.Path));

    await client.RemoveBundleTagAsync(BundleId, TagId, TestContext.Current.CancellationToken);
    Assert.Equal(HttpMethod.Delete, handler.Method);
  }

  [Fact]
  public async Task AddBundleTagAsync_Refused_Throws()
  {
    HeaderRecordingHandler handler = new(HttpStatusCode.Forbidden, string.Empty);

    await Assert.ThrowsAsync<ScriniumApiException>(() => Client(handler).AddBundleTagAsync(BundleId, TagId, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetAddableTagsAsync_ReadsTagsAndReason()
  {
    HeaderRecordingHandler handler = new(HttpStatusCode.OK, """{"tags":[],"reason":"AllApplied"}""");

    AddableTags addable = await Client(handler).GetAddableTagsAsync(BundleId, TestContext.Current.CancellationToken);

    Assert.Empty(addable.Tags);
    Assert.Equal(AddableTags.AllApplied, addable.Reason);
    Assert.Equal("/api/bundles/0198a3b4-0000-7000-8000-0000000000c1/tags/addable", handler.Path);
  }

  [Fact]
  public async Task GetBundleDetailsAsync_PropertiesFields_AreRead()
  {
    HeaderRecordingHandler handler = new(HttpStatusCode.OK, """
      {"bundleId":"0198a3b4-0000-7000-8000-0000000000c1","documentNumber":7,"fileTitle":null,"displayTitle":"Lease","createdAt":"2026-12-23T14:05:00Z",
       "createdBy":"you","pageCount":1,"files":[],"text":{"textLayer":1,"ocr":0,"pending":0},"access":{"people":1,"groups":0,"roles":0,"other":0},
       "canManageAccess":true,"title":"Lease","documentType":null,
       "tags":[{"id":"0198a3b4-0000-7000-8000-0000000000a1","name":"Finance","color":"teal","archived":false,"canRemove":true}],
       "propertiesVersion":3,"propertiesChangedAt":"2026-12-23T14:05:00Z","propertiesChangedBy":"You","canEdit":true}
      """);

    BundleDetails details = await Client(handler).GetBundleDetailsAsync(BundleId, TestContext.Current.CancellationToken);

    Assert.Equal(3, details.PropertiesVersion);
    Assert.True(details.CanEdit);
    Assert.Equal("You", details.PropertiesChangedBy);
    Assert.Equal(new BundleTag(TagId, "Finance", "teal", false, true), Assert.Single(details.Tags ?? []));
  }

  [Fact]
  public async Task UpdateBundlePropertiesAsync_NullChange_ThrowsArgumentNullException()
  {
    await Assert.ThrowsAsync<ArgumentNullException>(
      () => Client(new HeaderRecordingHandler(HttpStatusCode.OK, PropertiesJson)).UpdateBundlePropertiesAsync(BundleId, 1, null!, TestContext.Current.CancellationToken)); // null! tests the guard.
  }

  private static ScriniumApiClient Client(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, new FakeTimeProvider());

  // Records the last request's method, path, If-Match and body; answers with a fixed status and body.
  private sealed class HeaderRecordingHandler(HttpStatusCode status, string responseBody) : HttpMessageHandler
  {
    public HttpMethod? Method { get; private set; }

    public string? Path { get; private set; }

    public string? IfMatch { get; private set; }

    public string? Body { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      Method = request.Method;
      Path = request.RequestUri?.AbsolutePath;
      IfMatch = request.Headers.IfMatch.FirstOrDefault()?.Tag;
      Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
      return new HttpResponseMessage(status) { Content = new StringContent(responseBody, System.Text.Encoding.UTF8, "application/json") };
    }
  }
}