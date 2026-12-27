using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Health;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// The ServiceHeartbeats table on PostgreSQL (ADMIN-1): LastSeenAt and StoppedAt come from the database's clock
// (now()), not the process's, so a process with a wrong clock can't look alive. Each test uses its own instance id.
public sealed class HeartbeatRepositoryTests
{
  // A process clock far in the past: the database's clock must win.
  private static readonly DateTimeOffset WrongClock = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;

  public HeartbeatRepositoryTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task UpsertAsync_ProcessClockWrong_LastSeenAtIsTheDatabaseClockAndReportedAtTheProcesses()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string instanceId = "worker-" + Guid.NewGuid().ToString("N");
    DateTime before = DateTime.UtcNow.AddMinutes(-1);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      await new HeartbeatRepository(context, new FakeTimeProvider(WrongClock)).UpsertAsync(Report(instanceId), ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      ServiceHeartbeat row = (await new HeartbeatRepository(context, TimeProvider.System).ListAsync(ct)).Single(h => h.InstanceId == instanceId);
      Assert.InRange(row.LastSeenAt, before, DateTime.UtcNow.AddMinutes(1));
      Assert.Equal(WrongClock.UtcDateTime, row.ReportedAt);
      Assert.Equal(DateTimeKind.Utc, row.LastSeenAt.Kind);
      Assert.Equal(ScriniumMigrations.LatestKnown, row.MigrationId);
      Assert.Equal(DependencyCheckNames.PostgreSql, Assert.Single(row.ReadChecks()).Name);
    }
  }

  [ContainerFact]
  public async Task MarkStoppedAsync_ThenPrune_StopsWithTheDatabaseClockAndKeepsRecentRows()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string instanceId = "api-" + Guid.NewGuid().ToString("N");
    await using (ScriniumDbContext context = database.CreateContext())
    {
      HeartbeatRepository repository = new(context, new FakeTimeProvider(WrongClock));
      await repository.UpsertAsync(Report(instanceId), ct);
      await repository.MarkStoppedAsync(instanceId, ct);
      await repository.PruneAsync(TimeSpan.FromDays(1), ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      ServiceHeartbeat row = (await new HeartbeatRepository(context, TimeProvider.System).ListAsync(ct)).Single(h => h.InstanceId == instanceId);
      Assert.NotNull(row.StoppedAt);
      Assert.InRange(row.StoppedAt.Value, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));
    }
  }

  [ContainerFact]
  public async Task RemoveNotRunningAsync_StoppedSilentAndLive_KeepsTheLiveOneByTheDatabaseClock()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string suffix = Guid.NewGuid().ToString("N");
    (string stopped, string silent, string live) = ("a-stopped-" + suffix, "b-silent-" + suffix, "c-live-" + suffix);
    TimeSpan silentAfter = HeartbeatStates.SilentAfter(new HealthOptions().HeartbeatInterval);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      HeartbeatRepository repository = new(context, new FakeTimeProvider(WrongClock));
      foreach (string id in (string[])[stopped, silent, live])
      {
        await repository.UpsertAsync(Report(id), ct);
      }

      await repository.MarkStoppedAsync(stopped, ct);
      DateTime longAgo = await repository.GetDatabaseNowAsync(ct) - silentAfter - TimeSpan.FromSeconds(5);
      await context.ServiceHeartbeats.Where(h => h.InstanceId == silent).ExecuteUpdateAsync(s => s.SetProperty(h => h.LastSeenAt, longAgo), ct);

      Assert.Equal([stopped, silent], await repository.RemoveNotRunningAsync([live, silent, stopped], silentAfter, ct));
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyList<ServiceHeartbeat> rows = await new HeartbeatRepository(context, TimeProvider.System).ListAsync(ct);
      Assert.Equal([live], rows.Select(h => h.InstanceId).Where(id => id.EndsWith(suffix, StringComparison.Ordinal)));
    }
  }

  private static HeartbeatReport Report(string instanceId) =>
    new(
      instanceId,
      ServiceKind.Worker,
      "host",
      "1.0.0",
      WrongClock.UtcDateTime.AddHours(-1),
      WrongClock.UtcDateTime,
      ScriniumMigrations.LatestKnown,
      [new CheckedDependency(DependencyCheckNames.PostgreSql, CheckStatus.Healthy, TimeSpan.Zero, "Answers.", CheckedDependency.NoData)],
      null);
}