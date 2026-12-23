using System.Net;
using System.Text.Json.Nodes;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchIndexAdminTests
{
  private const string Live = "scrinium-20261201080000";
  private static readonly Uri Node = new("http://opensearch.test/");

  [Fact]
  public async Task GetLiveIndexAsync_AliasExists_ReturnsTheConcreteIndex()
  {
    RecordingHttpMessageHandler handler = new(new JsonObject { [Live] = new JsonObject { ["aliases"] = new JsonObject { ["scrinium"] = new JsonObject() } } }.ToJsonString());

    string? live = await Create(handler).GetLiveIndexAsync(TestContext.Current.CancellationToken);

    Assert.Equal(Live, live);
    Assert.Equal("/_alias/scrinium", Assert.Single(handler.Requests).Uri.AbsolutePath);
  }

  [Fact]
  public async Task GetLiveIndexAsync_NoAlias_ReturnsNull()
  {
    Assert.Null(await Create(new RecordingHttpMessageHandler("{}", HttpStatusCode.NotFound)).GetLiveIndexAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task CreateIndexAsync_Values_PutsTheMappingWithThoseSettings()
  {
    RecordingHttpMessageHandler handler = new();

    await Create(handler).CreateIndexAsync("scrinium-2", 3, 0, "-1", TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Put, "/scrinium-2"), (method, uri.AbsolutePath));
    JsonNode? index = JsonNode.Parse(body!)?["settings"]?["index"]; // The admin always sends a body.
    Assert.Equal(("3", "0", "-1"), (index?["number_of_shards"]?.GetValue<string>(), index?["number_of_replicas"]?.GetValue<string>(), index?["refresh_interval"]?.GetValue<string>()));
  }

  [Fact]
  public async Task DeleteIndexAsync_Missing_IsNotAnError()
  {
    RecordingHttpMessageHandler handler = new("{}", HttpStatusCode.NotFound);

    await Create(handler).DeleteIndexAsync("scrinium-2", TestContext.Current.CancellationToken);

    Assert.Equal(HttpMethod.Delete, Assert.Single(handler.Requests).Method);
  }

  [Fact]
  public async Task DeleteIndexAsync_TheAlias_ThrowsArgumentException()
  {
    await Assert.ThrowsAsync<ArgumentException>(() => Create(new RecordingHttpMessageHandler()).DeleteIndexAsync("scrinium", TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateSettingsAsync_Values_PutsReplicasAndRefreshOnTheIndex()
  {
    RecordingHttpMessageHandler handler = new();

    await Create(handler).UpdateSettingsAsync(Live, 2, "5s", TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Put, "/" + Live + "/_settings"), (method, uri.AbsolutePath));
    Assert.Equal("""{"index":{"number_of_replicas":"2","refresh_interval":"5s"}}""", body);
  }

  [Fact]
  public async Task UpdateSettingsAsync_Refused_ThrowsHttpRequestExceptionWithTheReason()
  {
    RecordingHttpMessageHandler handler = new("""{"error":"illegal_argument_exception"}""", HttpStatusCode.BadRequest);

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => Create(handler).UpdateSettingsAsync(Live, 2, "5s", TestContext.Current.CancellationToken));

    Assert.Contains("illegal_argument_exception", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task WaitForHealthAsync_TimedOut_ReturnsTheHealthItHas()
  {
    RecordingHttpMessageHandler handler = new("""{"status":"yellow","timed_out":true}""", HttpStatusCode.RequestTimeout);

    IndexHealth health = await Create(handler).WaitForHealthAsync(Live, IndexHealth.Green, TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

    Assert.Equal(IndexHealth.Yellow, health);
    Assert.Equal("/_cluster/health/" + Live + "?wait_for_status=green&timeout=60s", Assert.Single(handler.Requests).Uri.PathAndQuery);
  }

  [Fact]
  public async Task GetHealthAsync_Index_ReadsItsColour()
  {
    Assert.Equal(IndexHealth.Green, await Create(new RecordingHttpMessageHandler("""[{"health":"green"}]""")).GetHealthAsync(Live, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task MoveAliasAsync_FromLiveToTarget_PostsOneAliasesRequestRemovingAndAdding()
  {
    RecordingHttpMessageHandler handler = new();

    await Create(handler).MoveAliasAsync(Live, "scrinium-2", TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, "/_aliases"), (method, uri.AbsolutePath));
    Assert.Equal(
      """{"actions":[{"remove":{"index":"scrinium-20261201080000","alias":"scrinium"}},{"add":{"index":"scrinium-2","alias":"scrinium"}}]}""",
      body);
  }

  [Fact]
  public void BuildMoveAliasBody_NoOldIndex_OnlyAdds()
  {
    Assert.Equal("""{"actions":[{"add":{"index":"scrinium-2","alias":"scrinium"}}]}""", OpenSearchIndexAdmin.BuildMoveAliasBody("scrinium", null, "scrinium-2").ToJsonString());
  }

  [Fact]
  public void ParseSettings_Answer_ReadsShardsReplicasRefreshAndCreation()
  {
    string json = """{"scrinium-1":{"settings":{"index":{"number_of_shards":"2","number_of_replicas":"1","refresh_interval":"5s","creation_date":"1766483400000"}}}}""";

    SearchIndexSettings? settings = OpenSearchIndexAdmin.ParseSettings(json);

    Assert.Equal(new SearchIndexSettings("scrinium-1", 2, 1, "5s", DateTimeOffset.FromUnixTimeMilliseconds(1766483400000).UtcDateTime), settings);
  }

  [Fact]
  public void ParseSettings_NoRefreshInterval_IsOpenSearchsDefault()
  {
    SearchIndexSettings? settings = OpenSearchIndexAdmin.ParseSettings("""{"scrinium-1":{"settings":{"index":{"number_of_shards":"1","number_of_replicas":"0"}}}}""");

    Assert.Equal("1s", settings?.RefreshInterval);
  }

  [Theory]
  [InlineData("green", IndexHealth.Green)]
  [InlineData("yellow", IndexHealth.Yellow)]
  [InlineData("red", IndexHealth.Red)]
  [InlineData("purple", IndexHealth.Red)]
  [InlineData(null, IndexHealth.Red)]
  public void ParseHealth_Name_MapsToTheColour(string? name, IndexHealth expected)
  {
    Assert.Equal(expected, OpenSearchIndexAdmin.ParseHealth(name));
  }

  private static OpenSearchIndexAdmin Create(RecordingHttpMessageHandler handler) => new(new HttpClient(handler) { BaseAddress = Node }, "scrinium");
}