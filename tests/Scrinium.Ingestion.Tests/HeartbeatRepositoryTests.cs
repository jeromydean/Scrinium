using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Health;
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

  private HeartbeatReport Report(string id, string? work, ServiceKind service = ServiceKind.Worker, string host = "host") =>
    new(id, service, host, "1.0.0", Start.UtcDateTime.AddHours(-1), _time.GetUtcNow().UtcDateTime, "m", [new CheckedDependency("PostgreSQL", CheckStatus.Healthy, TimeSpan.Zero, "Answers.", CheckedDependency.NoData)], work);
}