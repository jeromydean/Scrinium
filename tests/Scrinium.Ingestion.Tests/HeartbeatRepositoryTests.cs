using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Health;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Infrastructure.Audit;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// ADMIN-1: heartbeats on SQLite (the TimeProvider stands in for the database clock here; PostgreSQL's now() is a container test).
public sealed class HeartbeatRepositoryTests : IDisposable
{
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly HeartbeatRepository _repository;

  public HeartbeatRepositoryTests()
  {
    _repository = new HeartbeatRepository(_database.Context, _time);
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task UpsertAsync_FirstAndNextHeartbeat_KeepsOneRowWithTheLatestValues()
  {
    await _repository.UpsertAsync(Report("worker-1", "1 job"), TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromSeconds(30));

    await _repository.UpsertAsync(Report("worker-1", null), TestContext.Current.CancellationToken);

    ServiceHeartbeat row = Assert.Single(await _repository.ListAsync(TestContext.Current.CancellationToken));
    Assert.Equal((Start.UtcDateTime.AddSeconds(30), (string?)null), (row.LastSeenAt, row.CurrentWork));
    Assert.Equal("PostgreSQL", Assert.Single(row.ReadChecks()).Name);
  }

  [Fact]
  public async Task MarkStoppedAsync_RunningRow_StopsItUntilTheNextHeartbeat()
  {
    await _repository.UpsertAsync(Report("api-1", null), TestContext.Current.CancellationToken);

    await _repository.MarkStoppedAsync("api-1", TestContext.Current.CancellationToken);
    ServiceHeartbeat stopped = Assert.Single(await _repository.ListAsync(TestContext.Current.CancellationToken));
    await _repository.UpsertAsync(Report("api-1", null), TestContext.Current.CancellationToken);

    Assert.Equal(Start.UtcDateTime, stopped.StoppedAt);
    Assert.Null(Assert.Single(await _repository.ListAsync(TestContext.Current.CancellationToken)).StoppedAt);
  }

  [Fact]
  public async Task MarkStoppedAsync_UnknownInstance_DoesNothing()
  {
    await _repository.MarkStoppedAsync("nobody", TestContext.Current.CancellationToken);

    Assert.Empty(await _repository.ListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task PruneAsync_RowsOlderThanTheRetention_AreDeleted()
  {
    await _repository.UpsertAsync(Report("old", null), TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromHours(23));
    await _repository.UpsertAsync(Report("recent", null), TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromHours(2));

    int deleted = await _repository.PruneAsync(TimeSpan.FromDays(1), TestContext.Current.CancellationToken);

    Assert.Equal(1, deleted);
    Assert.Equal(["recent"], (await _database.Context.ServiceHeartbeats.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)).Select(h => h.InstanceId));
  }

  [Fact]
  public async Task ListAsync_SeveralServices_OrdersByServiceThenHost()
  {
    await _repository.UpsertAsync(Report("p", null, ServiceKind.Processing, "b"), TestContext.Current.CancellationToken);
    await _repository.UpsertAsync(Report("w", null, ServiceKind.Worker, "a"), TestContext.Current.CancellationToken);
    await _repository.UpsertAsync(Report("a2", null, ServiceKind.Api, "z"), TestContext.Current.CancellationToken);
    await _repository.UpsertAsync(Report("a1", null, ServiceKind.Api, "y"), TestContext.Current.CancellationToken);

    Assert.Equal(["a1", "a2", "w", "p"], (await _repository.ListAsync(TestContext.Current.CancellationToken)).Select(h => h.InstanceId));
  }

  [Fact]
  public async Task PruneAsync_ZeroRetention_ThrowsArgumentOutOfRangeException()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _repository.PruneAsync(TimeSpan.Zero, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RemoveNotRunningAsync_MixedInstances_DeletesOnlyTheNamedStoppedAndSilentOnes()
  {
    await AddMixedAsync();

    IReadOnlyList<string> removed = await _repository.RemoveNotRunningAsync(["stopped", "silent", "live", "nobody", "silent"], SilentAfter, TestContext.Current.CancellationToken);

    Assert.Equal(["silent", "stopped"], removed);
    Assert.Equal(["live", "other-silent"], (await _repository.ListAsync(TestContext.Current.CancellationToken)).Select(h => h.InstanceId));
  }

  [Theory]
  [InlineData(90)]
  [InlineData(91)]
  public async Task RemoveNotRunningAsync_AroundTheLimit_AgreesWithTheStateShown(int secondsSinceSeen)
  {
    await _repository.UpsertAsync(Report("worker-1", null), TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromSeconds(secondsSinceSeen));
    ServiceHeartbeat row = Assert.Single(await _repository.ListAsync(TestContext.Current.CancellationToken));
    InstanceState state = HeartbeatStates.Of(row, _time.GetUtcNow().UtcDateTime, Interval);

    IReadOnlyList<string> removed = await _repository.RemoveNotRunningAsync(["worker-1"], SilentAfter, TestContext.Current.CancellationToken);

    Assert.Equal(state == InstanceState.Silent, removed.Count == 1);
    Assert.Equal(secondsSinceSeen > 90, removed.Count == 1);
  }

  [Fact]
  public async Task RemoveNotRunningAsync_ZeroSilentAfter_ThrowsArgumentOutOfRangeException()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _repository.RemoveNotRunningAsync(["a"], TimeSpan.Zero, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task InstanceRemovalService_MixedInstances_RemovesThemAndWritesTheEventWithTheActor()
  {
    await AddMixedAsync();

    int removed = await RemovalService().RemoveAsync(["stopped", "silent", "live"], TestContext.Current.CancellationToken);

    Assert.Equal(2, removed);
    OutboxMessage recorded = Assert.Single(await _database.Context.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
    Assert.Equal((OutboxMessageTypes.ServiceInstancesRemoved, OutboxPayload.For(new ServiceInstancesRemoved(["silent", "stopped"]))), (recorded.Type, recorded.Payload));
    TestActors.AssertRecorded(TestActors.Person, _time.GetUtcNow().UtcDateTime, recorded);
  }

  [Fact]
  public async Task InstanceRemovalService_OnlyRunningInstances_RemovesNothingAndWritesNoEvent()
  {
    await AddMixedAsync();

    int removed = await RemovalService().RemoveAsync(["live"], TestContext.Current.CancellationToken);

    Assert.Equal(0, removed);
    Assert.Empty(await _database.Context.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
  }

  private static TimeSpan Interval => new HealthOptions().HeartbeatInterval;

  private static TimeSpan SilentAfter => HeartbeatStates.SilentAfter(Interval);

  private InstanceRemovalService RemovalService() =>
    new(
      _database.Context,
      _repository,
      new AdminEventWriter(_database.Context, new SequentialIdGenerator(), TestActors.PersonOrigin, _time),
      Options.Create(new HealthOptions()));

  // Two silent, one stopped just now and one live.
  private async Task AddMixedAsync()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    await _repository.UpsertAsync(Report("silent", null), ct);
    await _repository.UpsertAsync(Report("other-silent", null), ct);
    _time.Advance(TimeSpan.FromMinutes(5));
    await _repository.UpsertAsync(Report("stopped", null), ct);
    await _repository.MarkStoppedAsync("stopped", ct);
    await _repository.UpsertAsync(Report("live", null), ct);
  }

  private HeartbeatReport Report(string id, string? work, ServiceKind service = ServiceKind.Worker, string host = "host") =>
    new(id, service, host, "1.0.0", Start.UtcDateTime.AddHours(-1), _time.GetUtcNow().UtcDateTime, "m", [new CheckedDependency("PostgreSQL", CheckStatus.Healthy, TimeSpan.Zero, "Answers.", CheckedDependency.NoData)], work);
}