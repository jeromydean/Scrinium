using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Health;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Ingestion.Tests;

// The PostgreSQL translation is covered by IndexStatusQueryTests in tests/Scrinium.Containers.Tests.
public sealed class IndexStatusServiceTests : IDisposable
{
  private static readonly DateTime Start = new(2026, 12, 22, 14, 0, 0, DateTimeKind.Utc);

  private readonly SqliteTestDatabase _database = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(Start));
  private readonly IndexStatusCache _cache;

  public IndexStatusServiceTests()
  {
    _cache = new IndexStatusCache(_time);
  }

  private ScriniumDbContext Db => _database.Context;

  [Fact]
  public async Task GetAsync_NoDeliveries_IsUpToDate()
  {
    IndexStatus status = await GetAsync();

    Assert.Equal(new IndexStatus(0, 0, null), status);
  }

  [Fact]
  public async Task GetAsync_PendingProcessedAndDead_CountsPendingAndDeadAndFindsTheOldestPending()
  {
    Identity done = await AddAsync(Start.AddMinutes(-9));
    Identity dead = await AddAsync(Start.AddMinutes(-8));
    await AddAsync(Start.AddMinutes(-5));
    await AddAsync(Start.AddMinutes(-2));
    await Db.OutboxDeliveries.Where(d => d.MessageId == done).ExecuteUpdateAsync(s => s.SetProperty(d => d.ProcessedAt, Start), TestContext.Current.CancellationToken);
    await Db.OutboxDeliveries.Where(d => d.MessageId == dead).ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, OutboxDispatcher.MaxAttempts), TestContext.Current.CancellationToken);

    IndexStatus status = await GetAsync();

    Assert.Equal(new IndexStatus(2, 1, Start.AddMinutes(-5)), status);
    Assert.Equal(DateTimeKind.Utc, status.OldestPendingAt?.Kind);
  }

  [Fact]
  public async Task GetAsync_WithinTheCacheDuration_AnswersFromTheCache()
  {
    await GetAsync();
    await AddAsync(Start);

    Assert.Equal(0, (await GetAsync()).PendingChanges);
    _time.Advance(IndexStatusCache.Duration);
    Assert.Equal(1, (await GetAsync()).PendingChanges);
  }

  [Fact]
  public async Task GetAsync_NewestRunningWorkerReportsTheMappingOutOfDate_NeedsRebuild()
  {
    await AddHeartbeatAsync("old", Start.AddMinutes(-2), CheckStatus.Healthy);
    await AddHeartbeatAsync("new", Start.AddMinutes(-1), CheckStatus.Unhealthy);

    Assert.True((await GetAsync()).NeedsRebuild);
  }

  [Fact]
  public async Task GetAsync_NewerOutOfDateReportCameFromAStoppedWorker_IgnoresIt()
  {
    await AddHeartbeatAsync("running", Start.AddMinutes(-2), CheckStatus.Healthy);
    await AddHeartbeatAsync("stopped", Start.AddMinutes(-1), CheckStatus.Unhealthy, stopped: true);

    Assert.False((await GetAsync()).NeedsRebuild);
  }

  [Fact]
  public async Task GetAsync_NoWorkerHeartbeats_DoesNotNeedARebuild()
  {
    Assert.False((await GetAsync()).NeedsRebuild);
  }

  public void Dispose()
  {
    _cache.Dispose();
    _database.Dispose();
  }

  private async Task<IndexStatus> GetAsync() =>
    await new IndexStatusService(Db, _cache).GetAsync(TestContext.Current.CancellationToken);

  private async Task<Identity> AddAsync(DateTime createdAt)
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());
    Db.OutboxMessages.Add(new OutboxMessage(id, OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(id), createdAt, TestActors.System, createdAt));
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return id;
  }

  private async Task AddHeartbeatAsync(string id, DateTime seenAt, CheckStatus mapping, bool stopped = false)
  {
    HeartbeatReport report = new(id, ServiceKind.Worker, "host", "1.0.0", Start.AddHours(-1), seenAt, "m", [new CheckedDependency(DependencyCheckNames.IndexMapping, mapping, TimeSpan.Zero, "Checked.", CheckedDependency.NoData)], null);
    ServiceHeartbeat heartbeat = ServiceHeartbeat.Create(report, seenAt);
    if (stopped)
    {
      heartbeat.MarkStopped(seenAt);
    }

    Db.ServiceHeartbeats.Add(heartbeat);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
  }
}