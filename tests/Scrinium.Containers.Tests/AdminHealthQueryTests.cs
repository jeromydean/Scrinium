using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Scrinium.Core.Health;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Worker;

namespace Scrinium.Containers.Tests;

// ADMIN-1 slice 3 on PostgreSQL and OpenSearch: the dead-letter retry SQL and its NOTIFY, the outbox and processing
// queue reads, the database size and largest tables, and the disk watermark settings.
public sealed class AdminHealthQueryTests
{
  private const string Worker = "host-a";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
  private static readonly TimeSpan WakeLimit = TimeSpan.FromSeconds(5);
  private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly OpenSearchFixture _openSearch;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly string _consumer = OutboxTestData.NewConsumer();

  public AdminHealthQueryTests(PostgresFixture postgres, OpenSearchFixture openSearch)
  {
    _postgres = postgres;
    _openSearch = openSearch;
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [ContainerFact]
  public async Task RetryDeadLettersAsync_DeadDelivery_IsClaimableAgainAndWakesTheWorker()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    OutboxMessage message = (await OutboxTestData.AddAsync(database, _consumer, [Now.UtcDateTime.AddMinutes(-5)], Ct))[0];
    await KillAsync(database, message.Id);
    RecordingLogger<PostgresNotifySignal> logger = new();
    string connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString) { ApplicationName = "retry-listener" }.ConnectionString;
    await using (NpgsqlDataSource dataSource = PostgresNotifySignal.CreateDataSource(connectionString))
    {
      PostgresNotifySignal signal = new(NotifyChannel.Outbox, dataSource, new OutboxSignalLatch(_time), _time, logger);
      using (OutboxSignalListener listener = new(signal))
      {
        await listener.StartAsync(Ct);
        Assert.True(await Poll.UntilAsync(() => Task.FromResult(logger.HasLogged("Listening for notifications on scrinium_outbox")), TimeSpan.FromSeconds(30), Ct));
        Assert.True(await Poll.UntilAsync(() => signal.WaitAsync(TimeSpan.Zero, Ct), WakeLimit, Ct));
        Task<bool> wait = signal.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Stopwatch elapsed = Stopwatch.StartNew();

        int retried;
        await using (ScriniumDbContext context = database.CreateContext())
        {
          retried = await new OutboxAdminRepository(context).RetryDeadLettersAsync([new DeadLetterKey(message.Id, _consumer)], Ct);
        }

        Assert.Equal(1, retried);
        Assert.Same(wait, await Task.WhenAny(wait, Task.Delay(WakeLimit, Ct)));
        Assert.True(elapsed.Elapsed < WakeLimit);
        await listener.StopAsync(Ct);
      }
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      OutboxRepository outbox = new(context, new UuidV7IdGenerator(_time), _time);
      Assert.Equal(message.Id, Assert.Single(await outbox.ClaimAsync(_consumer, Worker, 10, OutboxDispatcher.MaxAttempts, Lease, Ct)).Id);
    }
  }

  [ContainerFact]
  public async Task OutboxReads_DeadAndPending_TranslateOnPostgres()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Now.UtcDateTime.AddMinutes(-9), Now.UtcDateTime.AddMinutes(-3)], Ct);
    await KillAsync(database, messages[0].Id);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      OutboxAdminRepository repository = new(context);
      OutboxConsumerStatus status = Assert.Single(await repository.GetConsumersAsync([_consumer], Now.UtcDateTime.AddHours(-1), Ct));
      DeadLetter dead = Assert.Single(await repository.ListDeadLettersAsync(Ct), d => d.Consumer == _consumer);

      Assert.Equal((1, 1, (DateTime?)Now.UtcDateTime.AddMinutes(-3)), (status.Pending, status.Dead, status.OldestPendingAt));
      Assert.Equal((messages[0].Id, "failure 5"), (dead.MessageId, dead.Error));
    }
  }

  [ContainerFact]
  public async Task ProcessingQueue_Jobs_TranslateOnPostgres()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "a.pdf", ContentTypes.Pdf, 10, Convert.ToHexStringLower(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray()));
      context.SourceFiles.Add(file);
      await context.SaveChangesAsync(Ct);
      IngestionJobRepository jobs = new(context, _time);
      IngestionJob job = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), file.Id, Identity.FromGuid(Guid.NewGuid()), true, ContentTypes.Pdf, Now.AddHours(-1), TestPrincipals.Alice);
      await jobs.AddAsync(job, Ct);

      ProcessingBacklog queue = await new ProcessingQueueRepository(context).GetAsync(Now.UtcDateTime, new HealthThresholds(), Ct);

      Assert.Contains(queue.Stuck, s => s.JobId == job.Id && s.WaitingSince == Now.UtcDateTime.AddHours(-1));
      Assert.True(queue.Stages.Single(s => s.Stage == IngestionStage.Split).Waiting >= 1);
    }
  }

  [ContainerFact]
  public async Task DatabaseStats_Size_ReadsTheDatabaseAndItsLargestTablesAndTheLatestMigration()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      DatabaseStatsRepository stats = new(context);

      DatabaseSize? size = await stats.GetSizeAsync(Ct);
      string? latest = await stats.GetLatestAppliedMigrationAsync(Ct);

      Assert.NotNull(size);
      Assert.True(size.TotalBytes > 0);
      Assert.Equal(DatabaseSize.TablesListed, size.LargestTables.Count);
      Assert.Equal(size.LargestTables.OrderByDescending(t => t.Bytes).Select(t => t.Bytes), size.LargestTables.Select(t => t.Bytes));
      Assert.Equal(ScriniumMigrations.LatestKnown, latest);
    }
  }

  [ContainerFact]
  public async Task GetDiskWatermarksAsync_RealCluster_ParsesItsSettings()
  {
    OpenSearchTestIndex index = await _openSearch.IndexForAsync(GetType(), Ct);
    using (HttpClient client = index.CreateClient())
    {
      DiskWatermarks marks = await new OpenSearchClusterReader(client, index.Name).GetDiskWatermarksAsync(Ct);

      Assert.True(marks.Low.UsedPercent is not null || marks.Low.FreeBytes is not null);
      Assert.True(marks.LevelOf(1, 1_000_000) == DiskLevel.Fine);
    }
  }

  // Fails the delivery MaxAttempts times, so it is dead.
  private async Task KillAsync(PostgresTestDatabase database, Identity messageId)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      OutboxRepository repository = new(context, new UuidV7IdGenerator(_time), _time);
      for (int attempt = 1; attempt <= OutboxDispatcher.MaxAttempts; attempt++)
      {
        Assert.Contains(await repository.ClaimAsync(_consumer, Worker, 10, OutboxDispatcher.MaxAttempts, Lease, Ct), m => m.Id == messageId);
        await repository.FailAsync(_consumer, Worker, messageId, "failure " + attempt, Ct);
        _time.Advance(IngestionRetry.MaxDelay);
      }
    }
  }
}