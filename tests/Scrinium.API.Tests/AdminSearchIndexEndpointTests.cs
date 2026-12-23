using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using Scrinium.API.Endpoints;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Health;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.API.Tests;

// ADMIN-1 slice 2: the search index admin API. Each test gets its own host and database, since rebuilds are one at a time.
public sealed class AdminSearchIndexEndpointTests : IDisposable
{
  private const string Live = "scrinium-20261223090000";
  private const string AdminSubject = "search-admin";

  private readonly ScriniumApiFactory _factory = new();

  public AdminSearchIndexEndpointTests()
  {
    _factory.SearchAdmin.SetupGet(a => a.AliasName).Returns("scrinium");
    _factory.SearchAdmin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Live);
    _factory.SearchAdmin
      .Setup(a => a.GetSettingsAsync(Live, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchIndexSettings(Live, 2, 1, "5s", new DateTime(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc)));
    _factory.SearchCluster
      .Setup(c => c.GetClusterAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchClusterView("scrinium-cluster", IndexHealth.Yellow, [new SearchNode("node-1", ["data", "cluster_manager"], 41, 600, 400)], [new SearchShard(Live, 0, false, "UNASSIGNED", null, AllocationExplanations.SameNode)]));
  }

  public void Dispose() => _factory.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public static TheoryData<string, string> Routes => new()
  {
    { "GET", "/api/admin/search-index" },
    { "GET", "/api/admin/search-cluster" },
    { "POST", "/api/admin/search-index/rebuilds" },
    { "DELETE", "/api/admin/search-index/rebuilds/0193f000-0000-7000-8000-000000000001" },
    { "PUT", "/api/admin/search-index/settings" },
  };

  [Theory]
  [MemberData(nameof(Routes))]
  public async Task Route_NoToken_Returns401(string method, string path)
  {
    (HttpStatusCode status, _) = await SendAsync(method, path, null, null);

    Assert.Equal(HttpStatusCode.Unauthorized, status);
  }

  [Theory]
  [MemberData(nameof(Routes))]
  public async Task Route_UserWithoutSystemPermissions_Returns403(string method, string path)
  {
    (HttpStatusCode status, _) = await SendAsync(method, path, TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()), new { replicas = 1, refreshInterval = "1s" });

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task GetIndex_SystemAdmin_ShowsTheLiveIndexItsCountsSettingsAndMapping()
  {
    _factory.SearchCluster.Setup(c => c.GetIndexStatsAsync(Live, It.IsAny<CancellationToken>())).ReturnsAsync(new SearchIndexStats(10, 3, 2048));
    await AddWorkerHeartbeatAsync(CheckStatus.Unhealthy, "Field bundle_id is keyword in the index, long in the code.");

    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/search-index", AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(
      ("scrinium", Live, 10L, 3L, 0L, 2048L, 2, 1, "5s"),
      (body.GetProperty("alias").GetString(), body.GetProperty("index").GetString(), body.GetProperty("indexedSheets").GetInt64(), body.GetProperty("indexedBundles").GetInt64(),
        body.GetProperty("storedSheets").GetInt64(), body.GetProperty("sizeBytes").GetInt64(), body.GetProperty("shards").GetInt32(), body.GetProperty("replicas").GetInt32(), body.GetProperty("refreshInterval").GetString()));
    Assert.Equal(("out-of-date", "Field bundle_id is keyword in the index, long in the code."), (body.GetProperty("mapping").GetString(), body.GetProperty("mappingProblem").GetString()));
    Assert.Equal(JsonValueKind.Null, body.GetProperty("activeRebuild").ValueKind);
  }

  [Fact]
  public async Task GetIndex_OpenSearchDown_Returns503()
  {
    _factory.SearchAdmin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("refused"));

    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/search-index", AdminToken(), null);

    Assert.Equal((HttpStatusCode.ServiceUnavailable, AdminSearchIndexEndpoints.SearchDownDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task GetCluster_SystemAdmin_ShowsNodesAndExplainsUnassignedShards()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/search-cluster", AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(("scrinium-cluster", "yellow", 1), (body.GetProperty("name").GetString(), body.GetProperty("health").GetString(), body.GetProperty("dataNodes").GetInt32()));
    JsonElement shard = Assert.Single(body.GetProperty("shards").EnumerateArray());
    Assert.Equal(AllocationExplanations.SameNode, shard.GetProperty("unassignedReason").GetString());
  }

  [Fact]
  public async Task RequestRebuild_NoneActive_Returns202WithTheLiveSettingsAndWritesARequestedEventWithTheCaller()
  {
    (HttpStatusCode status, JsonElement body, Uri? location) = await SendWithLocationAsync("POST", "/api/admin/search-index/rebuilds", AdminToken(), new { });

    Assert.Equal(HttpStatusCode.Accepted, status);
    Guid id = body.GetProperty("id").GetGuid();
    Assert.Equal("/api/admin/search-index/rebuilds/" + id.ToString("D"), location?.OriginalString);
    Assert.Equal(("requested", 2, 1), (body.GetProperty("state").GetString(), body.GetProperty("shards").GetInt32(), body.GetProperty("replicas").GetInt32()));
    Assert.False(string.IsNullOrEmpty(body.GetProperty("requestedByName").GetString()));
    await AssertEventByAdminAsync(OutboxMessageTypes.SearchIndexRebuildRequested);
  }

  [Fact]
  public async Task RequestRebuild_ShardsAndReplicasGiven_UsesThem()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("POST", "/api/admin/search-index/rebuilds", AdminToken(), new { shards = 3, replicas = 0 });

    Assert.Equal((HttpStatusCode.Accepted, 3, 0), (status, body.GetProperty("shards").GetInt32(), body.GetProperty("replicas").GetInt32()));
  }

  [Fact]
  public async Task RequestRebuild_OneAlreadyActive_Returns409()
  {
    string token = AdminToken();
    await SendAsync("POST", "/api/admin/search-index/rebuilds", token, new { });

    (HttpStatusCode status, JsonElement body) = await SendAsync("POST", "/api/admin/search-index/rebuilds", token, new { });

    Assert.Equal((HttpStatusCode.Conflict, AdminSearchIndexEndpoints.RebuildActiveDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Theory]
  [InlineData(0, 0)]
  [InlineData(1, -1)]
  public async Task RequestRebuild_CountsOutOfRange_Returns400(int shards, int replicas)
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("POST", "/api/admin/search-index/rebuilds", AdminToken(), new { shards, replicas });

    Assert.Equal((HttpStatusCode.BadRequest, AdminSearchIndexEndpoints.BadCountsDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task CancelRebuild_WaitingRebuild_CancelsItAndWritesACancelledEventWithTheCaller()
  {
    string token = AdminToken();
    (_, JsonElement requested) = await SendAsync("POST", "/api/admin/search-index/rebuilds", token, new { });

    (HttpStatusCode status, JsonElement body) = await SendAsync("DELETE", "/api/admin/search-index/rebuilds/" + requested.GetProperty("id").GetGuid().ToString("D"), token, null);

    Assert.Equal((HttpStatusCode.OK, "cancelled"), (status, body.GetProperty("state").GetString()));
    await AssertEventByAdminAsync(OutboxMessageTypes.SearchIndexRebuildCancelled);
  }

  [Fact]
  public async Task CancelRebuild_AlreadyEnded_Returns409()
  {
    string token = AdminToken();
    (_, JsonElement requested) = await SendAsync("POST", "/api/admin/search-index/rebuilds", token, new { });
    string path = "/api/admin/search-index/rebuilds/" + requested.GetProperty("id").GetGuid().ToString("D");
    await SendAsync("DELETE", path, token, null);

    (HttpStatusCode status, JsonElement body) = await SendAsync("DELETE", path, token, null);

    Assert.Equal((HttpStatusCode.Conflict, AdminSearchIndexEndpoints.RebuildEndedDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task CancelRebuild_Unknown_Returns404()
  {
    (HttpStatusCode status, _) = await SendAsync("DELETE", "/api/admin/search-index/rebuilds/" + Guid.NewGuid().ToString("D"), AdminToken(), null);

    Assert.Equal(HttpStatusCode.NotFound, status);
  }

  [Fact]
  public async Task ChangeSettings_Valid_UpdatesTheLiveIndexAndWritesASettingsChangedEventWithOldAndNewValues()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("PUT", "/api/admin/search-index/settings", AdminToken(), new { replicas = 0, refreshInterval = "30s" });

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal((Live, 0, "30s", JsonValueKind.Null), (body.GetProperty("index").GetString(), body.GetProperty("replicas").GetInt32(), body.GetProperty("refreshInterval").GetString(), body.GetProperty("warning").ValueKind));
    _factory.SearchAdmin.Verify(a => a.UpdateSettingsAsync(Live, 0, "30s", It.IsAny<CancellationToken>()), Times.Once);
    OutboxMessage message = await AssertEventByAdminAsync(OutboxMessageTypes.SearchIndexSettingsChanged);
    JsonElement payload = JsonDocument.Parse(message.Payload).RootElement;
    Assert.Equal(
      (Live, 1, 0, "5s", "30s"),
      (payload.GetProperty("index").GetString(), payload.GetProperty("oldReplicas").GetInt32(), payload.GetProperty("newReplicas").GetInt32(), payload.GetProperty("oldRefreshInterval").GetString(), payload.GetProperty("newRefreshInterval").GetString()));
  }

  [Fact]
  public async Task ChangeSettings_MoreReplicasThanTheNodesCanPlace_WarnsThatTheIndexStaysYellow()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("PUT", "/api/admin/search-index/settings", AdminToken(), new { replicas = 1, refreshInterval = "1s" });

    Assert.Equal((HttpStatusCode.OK, AdminSearchIndexEndpoints.ReplicaWarning(1, 1)), (status, body.GetProperty("warning").GetString()));
  }

  [Theory]
  [InlineData(-1, "1s", AdminSearchIndexEndpoints.BadCountsDetail)]
  [InlineData(1, "soon", AdminSearchIndexEndpoints.BadRefreshDetail)]
  public async Task ChangeSettings_Invalid_Returns400AndChangesNothing(int replicas, string refreshInterval, string detail)
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("PUT", "/api/admin/search-index/settings", AdminToken(), new { replicas, refreshInterval });

    Assert.Equal((HttpStatusCode.BadRequest, detail), (status, body.GetProperty("detail").GetString()));
    _factory.SearchAdmin.Verify(a => a.UpdateSettingsAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ChangeSettings_NoIndexYet_Returns409()
  {
    _factory.SearchAdmin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

    (HttpStatusCode status, JsonElement body) = await SendAsync("PUT", "/api/admin/search-index/settings", AdminToken(), new { replicas = 0, refreshInterval = "1s" });

    Assert.Equal((HttpStatusCode.Conflict, AdminSearchIndexEndpoints.NoIndexDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Theory]
  [InlineData(CheckStatus.Unhealthy, true)]
  [InlineData(CheckStatus.Healthy, false)]
  public async Task IndexStatus_WorkerReportsTheMapping_SaysWhetherTheIndexNeedsARebuild(CheckStatus mapping, bool needsRebuild)
  {
    await AddWorkerHeartbeatAsync(mapping, "Checked.");

    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/status/index", TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()), null);

    Assert.Equal((HttpStatusCode.OK, needsRebuild), (status, body.GetProperty("needsRebuild").GetBoolean()));
  }

  // A member of the admins group, whom the test configuration makes a System administrator.
  private string AdminToken() =>
    TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(AdminSubject, "admin", [TestTokens.AdminsGroupId]));

  private async Task<OutboxMessage> AssertEventByAdminAsync(string type)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      OutboxMessage message = Assert.Single(await db.OutboxMessages.AsNoTracking().Where(m => m.Type == type).ToListAsync(Ct));
      Identity admin = (await db.Principals.AsNoTracking().SingleAsync(p => p.Kind == PrincipalKind.User && p.ExternalId == AdminSubject, Ct)).Id;
      Assert.Equal((admin, ActorKind.User), (message.ActorPrincipalId, message.ActorKind));
      return message;
    }
  }

  private async Task AddWorkerHeartbeatAsync(CheckStatus mapping, string description)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      HeartbeatReport report = new(
        "worker-" + Guid.NewGuid().ToString("N"),
        ServiceKind.Worker,
        "host-w",
        "1.0.0",
        DateTime.UtcNow.AddHours(-1),
        DateTime.UtcNow,
        "m",
        [new CheckedDependency(DependencyCheckNames.IndexMapping, mapping, TimeSpan.Zero, description, CheckedDependency.NoData)],
        null);
      db.ServiceHeartbeats.Add(ServiceHeartbeat.Create(report, DateTime.UtcNow));
      await db.SaveChangesAsync(Ct);
    }
  }

  private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(string method, string path, string? token, object? body)
  {
    (HttpStatusCode status, JsonElement json, _) = await SendWithLocationAsync(method, path, token, body);
    return (status, json);
  }

  private async Task<(HttpStatusCode Status, JsonElement Body, Uri? Location)> SendWithLocationAsync(string method, string path, string? token, object? body)
  {
    using (HttpRequestMessage request = new(new HttpMethod(method), path))
    {
      if (token is not null)
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      }

      if (body is not null)
      {
        request.Content = JsonContent.Create(body);
      }

      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, Ct);
      string text = await response.Content.ReadAsStringAsync(Ct);
      return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone(), response.Headers.Location);
    }
  }
}