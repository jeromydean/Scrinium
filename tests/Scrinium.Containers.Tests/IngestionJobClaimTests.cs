using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Worker;

namespace Scrinium.Containers.Tests;

// IngestionJobRepository.ClaimAsync's raw SQL (FOR UPDATE SKIP LOCKED), the IngestionJobs_Notify trigger
// and the ingestion_queue view from the IngestionJobs migration, on PostgreSQL. The SQLite
// IngestionJobRepositoryTests cover the rest of the repository. The tests of this class share one
// database and run one after another, so each starts by removing the jobs of the one before.
public sealed class IngestionJobClaimTests
{
  private const string WorkerA = "host-a/1";
  private const string WorkerB = "host-b/1";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);
  private static readonly TimeSpan WakeLimit = TimeSpan.FromSeconds(5);
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private const string QueueSql = """
    SELECT stage, jobs FROM ingestion_queue ORDER BY stage
    """;

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly RecordingLogger<PostgresNotifySignal> _logger = new();

  public IngestionJobClaimTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task ClaimAsync_TwoWorkersAtOnce_NeverGetTheSameJob()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    const int JobCount = 20;
    await AddJobsAsync(database, Enumerable.Repeat(Now.AddMinutes(-1), JobCount).ToArray(), ct);
    ConcurrentBag<Identity> claimed = [];

    await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(
      async () =>
      {
        while (await ClaimAsync(database, "host-" + worker, ct) is IngestionJob job)
        {
          claimed.Add(job.Id);
        }
      },
      ct)));

    Assert.Equal(JobCount, claimed.Count);
    Assert.Equal(JobCount, claimed.Distinct().Count());
  }

  [ContainerFact]
  public async Task ClaimAsync_DueJobs_TakesTheOneDueLongestAndLocksIt()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    List<IngestionJob> jobs = await AddJobsAsync(database, [Now.AddMinutes(-1), Now.AddMinutes(-3), Now.AddMinutes(5)], ct);

    IngestionJob? first = await ClaimAsync(database, WorkerA, ct);
    IngestionJob? second = await ClaimAsync(database, WorkerA, ct);
    IngestionJob? third = await ClaimAsync(database, WorkerA, ct);

    Assert.Equal(jobs[1].Id, first?.Id);
    Assert.Equal((WorkerA, (Now + Lease).UtcDateTime), (first?.LockedBy, first?.LockedUntil));
    Assert.Equal(jobs[0].Id, second?.Id);
    Assert.Null(third);
  }

  [ContainerFact]
  public async Task ClaimAsync_LeaseExpired_AnotherWorkerClaimsTheJobAndTheFirstCanNoLongerAdvanceIt()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    IngestionJob job = (await AddJobsAsync(database, [Now.AddMinutes(-1)], ct))[0];
    Assert.NotNull(await ClaimAsync(database, WorkerA, ct));
    Assert.Null(await ClaimAsync(database, WorkerB, ct));

    _time.Advance(Lease + TimeSpan.FromSeconds(1));
    IngestionJob? taken = await ClaimAsync(database, WorkerB, ct);

    Assert.Equal((job.Id, WorkerB), (taken?.Id, taken?.LockedBy));
    await using (ScriniumDbContext context = database.CreateContext())
    {
      IngestionJobRepository repository = new(context, _time);
      Assert.False(await repository.AdvanceAsync(job.Id, WorkerA, IngestionStage.Split, null, Lease, ct));
      Assert.True(await repository.AdvanceAsync(job.Id, WorkerB, IngestionStage.Split, null, Lease, ct));
    }
  }

  [ContainerFact]
  public async Task ClaimAsync_LeaseExpired_RecordsLeaseLostAtTheJobsStage()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    IngestionJob job = (await AddJobsAsync(database, [Now.AddMinutes(-1)], ct))[0];
    Assert.NotNull(await ClaimAsync(database, WorkerA, ct));
    _time.Advance(Lease + TimeSpan.FromSeconds(1));

    Assert.NotNull(await ClaimAsync(database, WorkerB, ct));

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IngestionJobEvent lost = Assert.Single(await context.IngestionJobEvents.AsNoTracking().Where(e => e.JobId == job.Id && e.Kind == IngestionJobEventKind.LeaseLost).ToListAsync(ct));
      Assert.Equal((IngestionStage.Split, IngestionJobRepository.LeaseLostDetail), (lost.Stage, lost.Detail));
      Assert.Empty(await context.IngestionJobEvents.AsNoTracking().Where(e => e.Kind == IngestionJobEventKind.LeaseLost && e.JobId != job.Id).ToListAsync(ct));
    }
  }

  [ContainerFact]
  public async Task Trigger_JobAdded_NotifiesAListeningProcessingWorker()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    string connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString) { ApplicationName = "ingestion-listener" }.ConnectionString;
    await using (NpgsqlDataSource dataSource = PostgresNotifySignal.CreateDataSource(connectionString))
    {
      PostgresNotifySignal signal = new(NotifyChannel.Ingestion, dataSource, new OutboxSignalLatch(_time), _time, _logger);
      using (OutboxSignalListener listener = new(signal))
      {
        await listener.StartAsync(ct);
        Assert.True(await Poll.UntilAsync(() => Task.FromResult(_logger.HasLogged("Listening for notifications on scrinium_ingestion")), TimeSpan.FromSeconds(30), ct));
        Assert.True(await Poll.UntilAsync(() => signal.WaitAsync(TimeSpan.Zero, ct), WakeLimit, ct));

        Task<bool> wait = signal.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Stopwatch elapsed = Stopwatch.StartNew();
        await AddJobsAsync(database, [Now], ct);

        Assert.Same(wait, await Task.WhenAny(wait, Task.Delay(WakeLimit, ct)));
        Assert.True(await wait);
        Assert.True(elapsed.Elapsed < WakeLimit);
        await listener.StopAsync(ct);
      }
    }
  }

  [ContainerFact]
  public async Task QueueView_UnfinishedJobs_AreCountedPerStage()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    List<IngestionJob> jobs = await AddJobsAsync(database, [Now.AddMinutes(-3), Now.AddMinutes(-2), Now.AddMinutes(-1)], ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      // The oldest goes to Extract; the next is finished and no longer counted.
      IngestionJobRepository repository = new(context, _time);
      Assert.Equal(jobs[0].Id, (await repository.ClaimAsync(WorkerA, Lease, ct))?.Id);
      Assert.True(await repository.AdvanceAsync(jobs[0].Id, WorkerA, IngestionStage.Split, null, Lease, ct));
      Assert.Equal(jobs[1].Id, (await repository.ClaimAsync(WorkerB, Lease, ct))?.Id);
      Assert.True(await repository.FailAsync(jobs[1].Id, WorkerB, "broken", null, ct));
    }

    List<(string Stage, long Jobs)> rows = await ReadQueueAsync(database, ct);

    Assert.Equal([("Extract", 1L), ("Split", 1L)], rows);
  }

  private async Task<PostgresTestDatabase> CleanDatabaseAsync(CancellationToken ct)
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.IngestionJobs.ExecuteDeleteAsync(ct);
    }

    return database;
  }

  // One owning job per due time, each for its own new source file; the bundle ids are not checked.
  private static async Task<List<IngestionJob>> AddJobsAsync(PostgresTestDatabase database, DateTimeOffset[] dueAt, CancellationToken ct)
  {
    List<IngestionJob> jobs = [];
    await using (ScriniumDbContext context = database.CreateContext())
    {
      foreach (DateTimeOffset due in dueAt)
      {
        SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "a.pdf", ContentTypes.Pdf, 10, Convert.ToHexStringLower(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray()));
        context.SourceFiles.Add(file);
        jobs.Add(IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), file.Id, Identity.FromGuid(Guid.NewGuid()), ownsSourceFile: true, ContentTypes.Pdf, due, TestPrincipals.Alice));
      }

      context.IngestionJobs.AddRange(jobs);
      await context.SaveChangesAsync(ct);
    }

    return jobs;
  }

  private async Task<IngestionJob?> ClaimAsync(PostgresTestDatabase database, string worker, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      return await new IngestionJobRepository(context, _time).ClaimAsync(worker, Lease, ct);
    }
  }

  private static async Task<List<(string Stage, long Jobs)>> ReadQueueAsync(PostgresTestDatabase database, CancellationToken ct)
  {
    List<(string Stage, long Jobs)> rows = [];
    await using (NpgsqlConnection connection = await database.OpenConnectionAsync(ct))
    await using (NpgsqlCommand command = new(QueueSql, connection))
    await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct))
    {
      while (await reader.ReadAsync(ct))
      {
        rows.Add((reader.GetString(0), reader.GetInt64(1)));
      }
    }

    return rows;
  }
}