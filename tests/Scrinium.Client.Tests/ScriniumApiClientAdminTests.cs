using System.Net;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;

namespace Scrinium.Client.Tests;

// ADMIN-1: the admin calls' paths, queries and bodies, and how incomplete answers are refused.
public sealed class ScriniumApiClientAdminTests
{
  private const string HealthJson = """
    {"checkedAt":"2026-12-23T14:00:00Z","checks":[{"name":"PostgreSQL","status":"healthy","durationMs":3,"description":"ok","data":{}}],
     "instances":[{"instanceId":"api-1","service":"api","host":"h","version":"1","startedAt":"2026-12-23T12:00:00Z","lastSeenAt":"2026-12-23T14:00:00Z",
       "reportedAt":"2026-12-23T14:00:00Z","stoppedAt":null,"state":"live","migrationId":"m","currentWork":null,"checks":[]}],
     "problems":[{"code":"no-instance","severity":"critical","title":"t","explanation":"e","action":"open-services","since":null}],
     "latestAppliedMigration":"m","outbox":[{"consumer":"search-indexer","pending":1,"dead":0,"oldestPendingAt":null,"processedLastHour":2}],
     "processing":{"stages":[{"stage":"split","waiting":1,"running":0,"backingOff":0}],"waiting":1,"running":0,"backingOff":0,"oldestWaitingSince":null,
       "runningByInstance":[],"stuck":[],"failures":[],"uploadsLastHour":0,"failedLastHour":0},
     "capacity":{"nodes":[],"lowWatermark":null,"highWatermark":null,"floodStageWatermark":null,"databaseBytes":null,"largestTables":[]},
     "searches":{"instanceId":"api-1","host":"h","startedAt":"2026-12-23T12:00:00Z","bucketSeconds":10,"buckets":[{"start":"2026-12-23T13:59:50Z",
       "searches":{"count":2,"failed":1,"totalMs":80.5,"openSearchCount":2,"openSearchFailed":0,"openSearchTotalMs":60,"tookTotalMs":40},
       "filterCounts":{"count":0,"failed":0,"totalMs":0,"openSearchCount":0,"openSearchFailed":0,"openSearchTotalMs":0,"tookTotalMs":0}}]}}
    """;

  private const string RebuildJson = """
    {"id":"11111111-1111-1111-1111-111111111111","state":"requested","targetIndex":null,"shards":2,"replicas":1,"requestedBy":"22222222-2222-2222-2222-222222222222",
     "requestedByName":"Admin","requestedAt":"2026-12-23T14:00:00Z","startedAt":null,"finishedAt":null,"done":0,"total":0,"ratePerSecond":0,"lastError":null,"cancelRequested":false}
    """;

  private const string MeJson = """
    {"principalId":"22222222-2222-2222-2222-222222222222","displayName":"Admin","permissions":["system.health"],
     "email":"admin@example.com","provider":"keycloak","groups":[{"id":"33333333-3333-3333-3333-333333333333","name":"admins"}],
     "roles":[{"key":"system-admin","name":"System administrator","through":["admins"]}],"accessCheckedAt":"2026-12-24T14:32:05+00:00"}
    """;

  private static readonly Uri Api = new("http://api.test/");

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task GetMeAsync_Answer_ReadsThePermissions()
  {
    RecordingHttpMessageHandler handler = new(MeJson);

    UserProfile me = await CreateClient(handler).GetMeAsync(Ct);

    Assert.Equal("http://api.test/api/me", Assert.Single(handler.Requests).Uri.AbsoluteUri);
    Assert.True(me.Has(UserProfile.SystemHealth));
    Assert.False(me.Has(UserProfile.SystemMaintain));
    Assert.Equal(("admin@example.com", "keycloak", "admins"), (me.Email, me.Provider, Assert.Single(me.Groups).Name));
    Assert.Equal(["admins"], Assert.Single(me.Roles).Through);
    Assert.Equal(new DateTimeOffset(2026, 12, 24, 14, 32, 5, TimeSpan.Zero), me.AccessCheckedAt);
  }

  [Theory]
  [InlineData("""{"displayName":"Admin","permissions":[],"roles":[]}""")]
  [InlineData("""{"displayName":"Admin","permissions":[],"groups":[]}""")]
  [InlineData("""{"displayName":"Admin","permissions":[],"groups":[],"roles":[{"key":"user","name":"User"}]}""")]
  public async Task GetMeAsync_WithoutGroupsOrRoles_Unreadable(string json)
  {
    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(new RecordingHttpMessageHandler(json)).GetMeAsync(Ct));
  }

  [Fact]
  public async Task GetHealthAsync_Answer_ParsesTheReport()
  {
    RecordingHttpMessageHandler handler = new(HealthJson);

    HealthReport report = await CreateClient(handler).GetHealthAsync(Ct);

    Assert.Equal("http://api.test/api/admin/health", Assert.Single(handler.Requests).Uri.AbsoluteUri);
    Assert.Equal(("no-instance", "api", "split"), (report.Problems[0].Code, report.Instances[0].Service, report.Processing.Stages[0].Stage));
  }

  [Fact]
  public async Task GetHealthAsync_Searches_AreRead()
  {
    HealthReport report = await CreateClient(new RecordingHttpMessageHandler(HealthJson)).GetHealthAsync(Ct);

    Assert.Equal(("api-1", "h", 10), (report.Searches.InstanceId, report.Searches.Host, report.Searches.BucketSeconds));
    Assert.Equal(new SearchGroupTotals(2, 1, 80.5, 2, 0, 60, 40), Assert.Single(report.Searches.Buckets).Searches);
  }

  [Theory]
  [InlineData("\"searches\":{\"instanceId\"", "\"other\":{\"instanceId\"")]
  [InlineData("\"buckets\":", "\"other\":")]
  [InlineData("\"bucketSeconds\":10", "\"bucketSeconds\":0")]
  public async Task GetHealthAsync_WithoutUsableSearches_Unreadable(string field, string replacement)
  {
    RecordingHttpMessageHandler handler = new(HealthJson.Replace(field, replacement, StringComparison.Ordinal));

    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetHealthAsync(Ct));
  }

  [Fact]
  public async Task GetHealthAsync_ProblemWithoutTitle_Unreadable()
  {
    RecordingHttpMessageHandler handler = new(HealthJson.Replace("\"title\":\"t\",", string.Empty, StringComparison.Ordinal));

    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetHealthAsync(Ct));
  }

  [Fact]
  public async Task GetHealthSummaryAsync_Answer_ReadsTheCounts()
  {
    RecordingHttpMessageHandler handler = new("""{"checkedAt":"2026-12-23T14:00:00Z","critical":2,"warning":1}""");

    HealthSummary summary = await CreateClient(handler).GetHealthSummaryAsync(Ct);

    Assert.Equal("http://api.test/api/admin/health/summary", Assert.Single(handler.Requests).Uri.AbsoluteUri);
    Assert.Equal((2, 1), (summary.Critical, summary.Warning));
  }

  [Theory]
  [InlineData(null, """{"all":true}""")]
  [InlineData("Timeout after <n> ms", """{"group":"Timeout after \u003Cn\u003E ms"}""")]
  public async Task RetryDeadLettersAsync_GroupOrAll_PostsTheChoice(string? group, string expectedBody)
  {
    RecordingHttpMessageHandler handler = new("""{"retried":4}""");

    int retried = await CreateClient(handler).RetryDeadLettersAsync(group, Ct);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, "http://api.test/api/admin/outbox/dead-letters/retry", expectedBody, 4), (method, uri.AbsoluteUri, body, retried));
  }

  [Fact]
  public async Task RemoveInstancesAsync_Ids_PostsThemAndReadsTheCount()
  {
    RecordingHttpMessageHandler handler = new("""{"removed":2}""");

    int removed = await CreateClient(handler).RemoveInstancesAsync(["worker-1", "api-1"], Ct);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal(
      (HttpMethod.Post, "http://api.test/api/admin/health/instances/remove", """{"instanceIds":["worker-1","api-1"]}""", 2),
      (method, uri.AbsoluteUri, body, removed));
  }

  [Fact]
  public async Task GetUploadStatsAsync_DaysAndZone_SendsThemInTheQuery()
  {
    RecordingHttpMessageHandler handler = new("""{"from":"2026-12-10","to":"2026-12-23","days":[{"day":"2026-12-23","uploads":5,"done":3,"failed":1,"running":1}]}""");

    UploadStats stats = await CreateClient(handler).GetUploadStatsAsync(14, "Europe/Berlin", Ct);

    Assert.Equal("http://api.test/api/admin/stats/uploads?days=14&tz=Europe%2FBerlin", Assert.Single(handler.Requests).Uri.AbsoluteUri);
    Assert.Equal(new UploadDayStats(new DateOnly(2026, 12, 23), 5, 3, 1, 1), Assert.Single(stats.Days));
  }

  [Fact]
  public async Task GetStageTimesAsync_DaysAndZone_SendsThemInTheQuery()
  {
    RecordingHttpMessageHandler handler = new("""{"from":"2026-12-17","to":"2026-12-23","stages":[{"stage":"split","medianSeconds":1.5,"p95Seconds":4,"count":9}]}""");

    StageTimes times = await CreateClient(handler).GetStageTimesAsync(7, "UTC", Ct);

    Assert.Equal("http://api.test/api/admin/stats/stage-times?days=7&tz=UTC", Assert.Single(handler.Requests).Uri.AbsoluteUri);
    Assert.Equal(new StageTimeStats("split", 1.5, 4, 9), Assert.Single(times.Stages));
  }

  [Fact]
  public async Task StartSearchIndexRebuildAsync_Values_PostsThem()
  {
    RecordingHttpMessageHandler handler = new(RebuildJson, HttpStatusCode.Accepted);

    SearchIndexRebuild rebuild = await CreateClient(handler).StartSearchIndexRebuildAsync(3, 0, Ct);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, "http://api.test/api/admin/search-index/rebuilds", """{"shards":3,"replicas":0}"""), (method, uri.AbsoluteUri, body));
    Assert.Equal(("requested", "Admin"), (rebuild.State, rebuild.RequestedByName));
  }

  [Fact]
  public async Task CancelSearchIndexRebuildAsync_Id_DeletesItsPathWithoutABody()
  {
    RecordingHttpMessageHandler handler = new(RebuildJson);

    await CreateClient(handler).CancelSearchIndexRebuildAsync(Guid.Parse("11111111-1111-1111-1111-111111111111"), Ct);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Delete, "http://api.test/api/admin/search-index/rebuilds/11111111-1111-1111-1111-111111111111", (string?)null), (method, uri.AbsoluteUri, body));
  }

  [Fact]
  public async Task ChangeSearchIndexSettingsAsync_Values_PutsThem()
  {
    RecordingHttpMessageHandler handler = new("""{"index":"scrinium-1","replicas":2,"refreshInterval":"5s","warning":null}""");

    SearchIndexSettingsResult result = await CreateClient(handler).ChangeSearchIndexSettingsAsync(2, "5s", Ct);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Put, "http://api.test/api/admin/search-index/settings", """{"replicas":2,"refreshInterval":"5s"}"""), (method, uri.AbsoluteUri, body));
    Assert.Equal((2, "5s"), (result.Replicas, result.RefreshInterval));
  }

  [Fact]
  public async Task GetSearchClusterAsync_Answer_ParsesNodesAndShards()
  {
    RecordingHttpMessageHandler handler = new("""{"name":"dev","health":"green","dataNodes":1,"nodes":[{"name":"n","roles":["data"],"heapUsedPercent":4,"diskUsedBytes":1,"diskFreeBytes":2}],"shards":[{"index":"i","shard":0,"primary":true,"state":"STARTED","node":"n","unassignedReason":null}]}""");

    SearchClusterReport cluster = await CreateClient(handler).GetSearchClusterAsync(Ct);

    Assert.Equal(("green", "n", "STARTED"), (cluster.Health, cluster.Nodes[0].Name, cluster.Shards[0].State));
  }

  private static ScriniumApiClient CreateClient(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, TimeProvider.System);
}