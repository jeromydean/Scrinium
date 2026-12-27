using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Health;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.API.Tests;

// ADMIN-1 slice 3: the outbox and processing admin API and the problems on the health page. Each test gets its own host and database.
public sealed class AdminQueueEndpointTests : IDisposable
{
  private const string AdminSubject = "queue-admin";
  private const string RemovePath = "/api/admin/health/instances/remove";
  private const string SecretFileName = "secret-salary-review.pdf";

  private readonly ScriniumApiFactory _factory = new();

  public void Dispose() => _factory.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public static TheoryData<string, string> Routes => new()
  {
    { "GET", "/api/admin/outbox" },
    { "GET", "/api/admin/outbox/dead-letters" },
    { "POST", "/api/admin/outbox/dead-letters/retry" },
    { "GET", "/api/admin/processing" },
    { "GET", "/api/admin/health/summary" },
    { "POST", "/api/admin/health/instances/remove" },
    { "GET", "/api/admin/stats/uploads" },
    { "GET", "/api/admin/stats/stage-times" },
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
    (HttpStatusCode status, _) = await SendAsync(method, path, TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()), new { all = true });

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task GetOutbox_DeadLetters_GroupedByReason()
  {
    await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "Timeout after 300 ms");
    await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "Timeout after 912 ms");
    await AddDeliveryAsync(0, null);

    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/outbox", AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    List<JsonElement> consumers = body.GetProperty("consumers").EnumerateArray().ToList();
    Assert.Equal([OutboxSubscriptions.AccessTagReapply, OutboxSubscriptions.SearchIndexer], consumers.Select(c => c.GetProperty("consumer").GetString()));
    JsonElement consumer = consumers.Single(c => c.GetProperty("consumer").GetString() == OutboxSubscriptions.SearchIndexer);
    Assert.Equal((1, 2), (consumer.GetProperty("pending").GetInt32(), consumer.GetProperty("dead").GetInt32()));
    JsonElement group = Assert.Single(body.GetProperty("deadLetterGroups").EnumerateArray());
    Assert.Equal(("Timeout after <n> ms", 2), (group.GetProperty("key").GetString(), group.GetProperty("count").GetInt32()));
  }

  [Fact]
  public async Task ListDeadLetters_ByGroupInPages_WalksEveryOneOnce()
  {
    List<Guid> timeouts = [];
    for (int i = 0; i < 3; i++)
    {
      timeouts.Add((await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "Timeout after " + i + " ms", DateTime.UtcNow.AddMinutes(i))).Value);
    }

    await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "Refused");

    (HttpStatusCode status, JsonElement first) = await SendAsync("GET", "/api/admin/outbox/dead-letters?limit=2&group=" + Uri.EscapeDataString("Timeout after <n> ms"), AdminToken(), null);
    string cursor = first.GetProperty("nextCursor").GetString() ?? throw new InvalidOperationException("A next page was expected.");
    (_, JsonElement second) = await SendAsync("GET", "/api/admin/outbox/dead-letters?limit=2&group=" + Uri.EscapeDataString("Timeout after <n> ms") + "&cursor=" + Uri.EscapeDataString(cursor), AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(timeouts, first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray()).Select(i => i.GetProperty("messageId").GetGuid()));
    Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
  }

  [Theory]
  [InlineData("?cursor=not-a-cursor")]
  [InlineData("?limit=0")]
  [InlineData("?limit=201")]
  public async Task ListDeadLetters_BadQuery_Returns400(string query)
  {
    (HttpStatusCode status, _) = await SendAsync("GET", "/api/admin/outbox/dead-letters" + query, AdminToken(), null);

    Assert.Equal(HttpStatusCode.BadRequest, status);
  }

  [Fact]
  public async Task Retry_All_ResetsThemAndWritesTheEventWithTheAdmin()
  {
    Identity first = await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "a");
    await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "b");

    (HttpStatusCode status, JsonElement body) = await SendAsync("POST", "/api/admin/outbox/dead-letters/retry", AdminToken(), new { all = true });

    Assert.Equal((HttpStatusCode.OK, 2), (status, body.GetProperty("retried").GetInt32()));
    OutboxMessage recorded = await AssertEventByAdminAsync(OutboxMessageTypes.OutboxDeliveriesRetried);
    Assert.Equal(OutboxPayload.For(new DeadLettersRetried(2, DeadLetterSelection.ByAll, null)), recorded.Payload);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.Equal(0, (await db.OutboxDeliveries.AsNoTracking().SingleAsync(d => d.MessageId == first, Ct)).Attempts);
    }
  }

  [Fact]
  public async Task Retry_ByGroup_RetriesOnlyThatReason()
  {
    await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "Timeout after 1 ms");
    await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "Refused");

    (HttpStatusCode status, JsonElement body) = await SendAsync("POST", "/api/admin/outbox/dead-letters/retry", AdminToken(), new { group = "Timeout after <n> ms" });

    Assert.Equal((HttpStatusCode.OK, 1), (status, body.GetProperty("retried").GetInt32()));
  }

  [Fact]
  public async Task Retry_ByIds_RetriesThoseDeliveries()
  {
    Identity chosen = await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "x");
    await AddDeliveryAsync(OutboxDispatcher.MaxAttempts, "x");

    (HttpStatusCode status, JsonElement body) = await SendAsync(
      "POST",
      "/api/admin/outbox/dead-letters/retry",
      AdminToken(),
      new { deliveries = new[] { new { messageId = chosen.Value, consumer = OutboxSubscriptions.SearchIndexer } } });

    Assert.Equal((HttpStatusCode.OK, 1), (status, body.GetProperty("retried").GetInt32()));
  }

  public static TheoryData<string> BadRetries => new()
  {
    """{}""",
    """{"all":true,"group":"x"}""",
    """{"all":false}""",
    """{"deliveries":[{"messageId":"00000000-0000-0000-0000-000000000000","consumer":"search-indexer"}]}""",
    """{"deliveries":[{"messageId":"0193f000-0000-7000-8000-000000000001"}]}""",
  };

  [Theory]
  [MemberData(nameof(BadRetries))]
  public async Task Retry_NotExactlyOneChoice_Returns400(string json)
  {
    (HttpStatusCode status, JsonElement body) = await SendRawAsync("POST", "/api/admin/outbox/dead-letters/retry", AdminToken(), json);

    Assert.Equal((HttpStatusCode.BadRequest, AdminOutboxEndpoints.BadRetryDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task RemoveInstances_MixedList_RemovesThoseNotRunningAndWritesTheEventWithTheAdmin()
  {
    DateTime now = DateTime.UtcNow;
    await AddHeartbeatAsync("live", now);
    await AddHeartbeatAsync("silent", now.AddHours(-1));
    await AddHeartbeatAsync("unlisted", now.AddHours(-1));

    (HttpStatusCode status, JsonElement body) = await SendAsync("POST", RemovePath, AdminToken(), new RemoveInstancesRequest(["live", "silent", "nobody"]));

    Assert.Equal((HttpStatusCode.OK, 1), (status, body.GetProperty("removed").GetInt32()));
    OutboxMessage recorded = await AssertEventByAdminAsync(OutboxMessageTypes.ServiceInstancesRemoved);
    Assert.Equal(OutboxPayload.For(new ServiceInstancesRemoved(["silent"])), recorded.Payload);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.Equal(["live", "unlisted"], await db.ServiceHeartbeats.AsNoTracking().Select(h => h.InstanceId).Order().ToListAsync(Ct));
    }
  }

  public static TheoryData<string> BadRemovals => new()
  {
    """{}""",
    """{"instanceIds":[]}""",
    """{"instanceIds":["worker-1"," "]}""",
    JsonSerializer.Serialize(new { instanceIds = Enumerable.Range(0, AdminHealthEndpoints.MaxRemovedInstances + 1).Select(i => "worker-" + i) }),
  };

  [Theory]
  [MemberData(nameof(BadRemovals))]
  public async Task RemoveInstances_NoBlankOrTooManyIds_Returns400(string json)
  {
    (HttpStatusCode status, JsonElement body) = await SendRawAsync("POST", RemovePath, AdminToken(), json);

    Assert.Equal((HttpStatusCode.BadRequest, AdminHealthEndpoints.BadRemovalDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task GetProcessing_StuckAndFailedJobs_ShowsThemWithoutFileNames()
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", SecretFileName, ContentTypes.Pdf, 10, new string('b', SourceFile.ContentHashLength));
      db.SourceFiles.Add(file);
      await db.SaveChangesAsync(Ct);
      IngestionJobRepository jobs = new(db, TimeProvider.System);
      IngestionJob waiting = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), file.Id, Identity.FromGuid(Guid.NewGuid()), true, ContentTypes.Pdf, DateTimeOffset.UtcNow.AddHours(-1), _factory.DevUserId);
      IngestionJob failing = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), file.Id, Identity.FromGuid(Guid.NewGuid()), true, ContentTypes.Pdf, DateTimeOffset.UtcNow.AddMinutes(-1), _factory.DevUserId);
      await jobs.AddAsync(failing, Ct);
      Assert.Equal(failing.Id, (await jobs.ClaimAsync("p/0", TimeSpan.FromMinutes(5), Ct))?.Id);
      await jobs.FailAsync(failing.Id, "p/0", "IOException: Timeout after 30000 ms", null, Ct);
      await jobs.AddAsync(waiting, Ct);
    }

    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/processing", AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.DoesNotContain(SecretFileName, body.GetRawText(), StringComparison.Ordinal);
    Assert.Equal(1, body.GetProperty("waiting").GetInt32());
    JsonElement stuck = Assert.Single(body.GetProperty("stuck").EnumerateArray());
    Assert.Equal("split", stuck.GetProperty("stage").GetString());
    JsonElement failure = Assert.Single(body.GetProperty("failures").EnumerateArray());
    Assert.Equal(("split", "IOException: Timeout after <n> ms", 1), (failure.GetProperty("stage").GetString(), failure.GetProperty("reason").GetString(), failure.GetProperty("count").GetInt32()));
  }

  [Fact]
  public async Task GetHealth_NoWorkers_ListsProblemsAndCapacity()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/health", AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    JsonElement problem = body.GetProperty("problems").EnumerateArray().First();
    Assert.Equal((HealthProblemCodes.NoInstance, "critical", "open-services"), (problem.GetProperty("code").GetString(), problem.GetProperty("severity").GetString(), problem.GetProperty("action").GetString()));
    Assert.Equal(JsonValueKind.Array, body.GetProperty("capacity").GetProperty("nodes").ValueKind);
    Assert.Equal([OutboxSubscriptions.AccessTagReapply, OutboxSubscriptions.SearchIndexer], body.GetProperty("outbox").EnumerateArray().Select(c => c.GetProperty("consumer").GetString()));
    Assert.Equal(0, body.GetProperty("processing").GetProperty("waiting").GetInt32());
  }

  [Fact]
  public async Task GetSummary_NoWorkers_CountsBySeverity()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/health/summary", AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal((2, 0), (body.GetProperty("critical").GetInt32(), body.GetProperty("warning").GetInt32()));
  }

  [Fact]
  public async Task GetUploadStats_DaysAndTimeZone_OneRowPerDayEndingTodayThere()
  {
    await AddFinishedSplitAsync();
    TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Kiritimati");
    DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);

    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/stats/uploads?days=3&tz=" + Uri.EscapeDataString(zone.Id), AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal((IsoDate(today.AddDays(-2)), IsoDate(today)), (body.GetProperty("from").GetString(), body.GetProperty("to").GetString()));
    List<JsonElement> days = body.GetProperty("days").EnumerateArray().ToList();
    Assert.Equal(3, days.Count);
    Assert.Equal((1, 1), (days[^1].GetProperty("uploads").GetInt32(), days[^1].GetProperty("running").GetInt32()));
  }

  [Fact]
  public async Task GetUploadStats_NoQuery_FourteenDaysInUtc()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/stats/uploads", AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(AdminStatsEndpoints.DefaultUploadDays, body.GetProperty("days").GetArrayLength());
  }

  [Fact]
  public async Task GetStageTimes_FinishedStage_ListsItsTimes()
  {
    await AddFinishedSplitAsync();

    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", "/api/admin/stats/stage-times?tz=Europe%2FBerlin", AdminToken(), null);

    Assert.Equal(HttpStatusCode.OK, status);
    JsonElement stage = Assert.Single(body.GetProperty("stages").EnumerateArray());
    Assert.Equal(("split", 1), (stage.GetProperty("stage").GetString(), stage.GetProperty("count").GetInt32()));
    Assert.True(stage.GetProperty("p95Seconds").GetDouble() >= stage.GetProperty("medianSeconds").GetDouble());
  }

  [Theory]
  [InlineData("/api/admin/stats/uploads?tz=Mars%2FOlympus", TimeZoneParameter.BadTimeZoneDetail)]
  [InlineData("/api/admin/stats/stage-times?tz=not-a-zone", TimeZoneParameter.BadTimeZoneDetail)]
  [InlineData("/api/admin/stats/uploads?days=0", null)]
  [InlineData("/api/admin/stats/stage-times?days=91", null)]
  public async Task GetStats_BadQuery_Returns400(string path, string? detail)
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync("GET", path, AdminToken(), null);

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal(detail ?? AdminStatsEndpoints.BadDaysDetail, body.GetProperty("detail").GetString());
  }

  private static string IsoDate(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

  private string AdminToken() =>
    TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(AdminSubject, "admin", [TestTokens.AdminsGroupId]));

  // A job whose split stage finished; it is still running.
  private async Task AddFinishedSplitAsync()
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "file.pdf", ContentTypes.Pdf, 10, new string('c', SourceFile.ContentHashLength));
      db.SourceFiles.Add(file);
      await db.SaveChangesAsync(Ct);
      IngestionJobRepository jobs = new(db, TimeProvider.System);
      IngestionJob job = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), file.Id, Identity.FromGuid(Guid.NewGuid()), true, ContentTypes.Pdf, DateTimeOffset.UtcNow, _factory.DevUserId);
      await jobs.AddAsync(job, Ct);
      Assert.Equal(job.Id, (await jobs.ClaimAsync("p/0", TimeSpan.FromMinutes(5), Ct))?.Id);
      Assert.True(await jobs.AdvanceAsync(job.Id, "p/0", IngestionStage.Split, null, TimeSpan.FromMinutes(5), Ct));
    }
  }

  private async Task AddHeartbeatAsync(string instanceId, DateTime seenAt)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      HeartbeatReport report = new(instanceId, ServiceKind.Worker, "host-w", "1.0.0", seenAt.AddHours(-1), seenAt, "20261223000000_Test", [], null);
      db.ServiceHeartbeats.Add(ServiceHeartbeat.Create(report, seenAt));
      await db.SaveChangesAsync(Ct);
    }
  }

  private async Task<Identity> AddDeliveryAsync(int attempts, string? error, DateTime? createdAt = null)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Identity id = Identity.FromGuid(Guid.NewGuid());
      DateTime at = createdAt ?? DateTime.UtcNow;
      Actor actor = Actor.ForSystem(Identity.FromGuid(Guid.NewGuid()));
      db.OutboxMessages.Add(new OutboxMessage(id, OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), at, actor, at));
      await db.SaveChangesAsync(Ct);
      await db.OutboxDeliveries
        .Where(d => d.MessageId == id)
        .ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, attempts).SetProperty(d => d.LastError, error), Ct);
      return id;
    }
  }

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

  private Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(string method, string path, string? token, object? body) =>
    SendCoreAsync(method, path, token, body is null ? null : JsonContent.Create(body));

  private Task<(HttpStatusCode Status, JsonElement Body)> SendRawAsync(string method, string path, string token, string json) =>
    SendCoreAsync(method, path, token, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

  private async Task<(HttpStatusCode Status, JsonElement Body)> SendCoreAsync(string method, string path, string? token, HttpContent? content)
  {
    using (HttpRequestMessage request = new(new HttpMethod(method), path))
    {
      if (token is not null)
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      }

      request.Content = content;
      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, Ct);
      string text = await response.Content.ReadAsStringAsync(Ct);
      return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }
  }
}