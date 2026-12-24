using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.API.Endpoints;
using Scrinium.Core.Health;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// ADMIN-1 slice 1: the anonymous probes and GET /api/admin/health (system.health).
public sealed class HealthEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private readonly ScriniumApiFactory _factory;

  public HealthEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Theory]
  [InlineData("/health/live")]
  [InlineData("/health/ready")]
  public async Task Probe_NoToken_AnswersHealthyWithNoDetails(string path)
  {
    HttpResponseMessage response = await _factory.CreateClient().GetAsync(path, TestContext.Current.CancellationToken);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(DependencyCheckNames.PostgreSql)]
  [InlineData(DependencyCheckNames.OpenSearch)]
  [InlineData(DependencyCheckNames.BlobStorage)]
  public async Task Ready_ARequiredCheckFails_Answers503Unhealthy(string failing)
  {
    using (WebApplicationFactory<Program> factory = WithChecks((failing, HealthStatus.Unhealthy)))
    {
      HttpResponseMessage response = await factory.CreateClient().GetAsync("/health/ready", TestContext.Current.CancellationToken);

      Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
      Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task Ready_OnlyTheIdentityProviderFailsOrACheckIsDegraded_StaysReady()
  {
    using (WebApplicationFactory<Program> factory = WithChecks((DependencyCheckNames.IdentityProvider("keycloak"), HealthStatus.Unhealthy), (DependencyCheckNames.OpenSearch, HealthStatus.Degraded)))
    {
      HttpResponseMessage response = await factory.CreateClient().GetAsync("/health/ready", TestContext.Current.CancellationToken);

      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
  }

  [Fact]
  public async Task Live_EveryCheckFails_StaysHealthy()
  {
    using (WebApplicationFactory<Program> factory = WithChecks((DependencyCheckNames.PostgreSql, HealthStatus.Unhealthy)))
    {
      HttpResponseMessage response = await factory.CreateClient().GetAsync("/health/live", TestContext.Current.CancellationToken);

      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
  }

  [Fact]
  public async Task AdminHealth_NoToken_Returns401()
  {
    HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/admin/health", TestContext.Current.CancellationToken);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task AdminHealth_WithoutSystemHealth_Returns403()
  {
    (HttpStatusCode status, _) = await GetAsync("/api/admin/health", TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()));

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task AdminHealth_SystemAdmin_ListsTheApiChecksAndEveryHeartbeat()
  {
    string instanceId = "processing-" + Guid.NewGuid().ToString("N");
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      HeartbeatReport report = new(
        instanceId,
        ServiceKind.Processing,
        "host-p",
        "1.2.3",
        DateTime.UtcNow.AddHours(-1),
        DateTime.UtcNow,
        "20261223000000_Test",
        [new CheckedDependency(DependencyCheckNames.Tika, CheckStatus.Unhealthy, TimeSpan.Zero, "Connection refused", CheckedDependency.NoData)],
        "1 job");
      db.ServiceHeartbeats.Add(ServiceHeartbeat.Create(report, DateTime.UtcNow));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    (HttpStatusCode status, JsonElement body) = await GetAsync("/api/admin/health", AdminToken());

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(
      DependencyCheckNames.Readiness.Order(StringComparer.Ordinal),
      body.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("name").GetString()!).Order(StringComparer.Ordinal));
    JsonElement instance = body.GetProperty("instances").EnumerateArray().Single(i => i.GetProperty("instanceId").GetString() == instanceId);
    Assert.Equal(("processing", "host-p", "1.2.3", "live", "1 job"), (
      instance.GetProperty("service").GetString(),
      instance.GetProperty("host").GetString(),
      instance.GetProperty("version").GetString(),
      instance.GetProperty("state").GetString(),
      instance.GetProperty("currentWork").GetString()));
    JsonElement check = instance.GetProperty("checks").EnumerateArray().Single();
    Assert.Equal(("Tika", "unhealthy", "Connection refused"), (check.GetProperty("name").GetString(), check.GetProperty("status").GetString(), check.GetProperty("description").GetString()));
  }

  [Fact]
  public async Task AdminHealth_SystemAdmin_ReturnsThisProcessesSearchWindow()
  {
    (HttpStatusCode status, JsonElement body) = await GetAsync("/api/admin/health", AdminToken());

    Assert.Equal(HttpStatusCode.OK, status);
    HeartbeatIdentity identity = _factory.Services.GetRequiredService<HeartbeatIdentity>();
    JsonElement searches = body.GetProperty("searches");
    Assert.Equal((identity.InstanceId, identity.Host, identity.StartedAt, 10), (
      searches.GetProperty("instanceId").GetString(),
      searches.GetProperty("host").GetString(),
      searches.GetProperty("startedAt").GetDateTime(),
      searches.GetProperty("bucketSeconds").GetInt32()));
    JsonElement[] buckets = [.. searches.GetProperty("buckets").EnumerateArray()];
    Assert.Equal(180, buckets.Length);
    Assert.Equal(TimeSpan.FromSeconds(10), buckets[1].GetProperty("start").GetDateTime() - buckets[0].GetProperty("start").GetDateTime());
    Assert.Equal(DateTimeKind.Utc, buckets[0].GetProperty("start").GetDateTime().Kind);
    Assert.Equal(
      ["count", "failed", "totalMs", "openSearchCount", "openSearchFailed", "openSearchTotalMs", "tookTotalMs"],
      buckets[0].GetProperty("searches").EnumerateObject().Select(p => p.Name));
    Assert.Equal(JsonValueKind.Object, buckets[0].GetProperty("filterCounts").ValueKind);
  }

  [Fact]
  public void SearchActivityResponseFrom_Window_MapsEveryTotal()
  {
    DateTime start = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
    SearchActivityWindow window = new(
      start.AddSeconds(12),
      TimeSpan.FromSeconds(10),
      [new SearchActivityBucket(start, new SearchGroupTotals(new SearchLayerTotals(1, 2, 3), new SearchLayerTotals(4, 5, 6), 7), new SearchGroupTotals(new SearchLayerTotals(8, 9, 10), new SearchLayerTotals(11, 12, 13), 14))]);

    SearchActivityResponse response = SearchActivityResponse.From(window, new HeartbeatIdentity(ServiceKind.Api, "api-1", "host-1", "1.0", start.AddHours(-1), false));

    Assert.Equal(("api-1", "host-1", start.AddHours(-1), 10), (response.InstanceId, response.Host, response.StartedAt, response.BucketSeconds));
    Assert.Equal(
      new SearchActivityBucketResponse(start, new SearchGroupTotalsResponse(1, 2, 3, 4, 5, 6, 7), new SearchGroupTotalsResponse(8, 9, 10, 11, 12, 13, 14)),
      Assert.Single(response.Buckets));
  }

  // A member of the admins group, whom the test configuration makes a System administrator.
  private string AdminToken() =>
    TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [TestTokens.AdminsGroupId]));

  private WebApplicationFactory<Program> WithChecks(params (string Name, HealthStatus Status)[] overrides) =>
    _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => FixedDependencyCheck.Replace(services, overrides)));

  private async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(string path, string token)
  {
    using (HttpRequestMessage request = new(HttpMethod.Get, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      string text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
      return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }
  }
}