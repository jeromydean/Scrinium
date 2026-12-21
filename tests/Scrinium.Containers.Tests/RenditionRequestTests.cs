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

// RenditionRequestRepository's raw SQL (INSERT ... ON CONFLICT and the claim with FOR UPDATE SKIP
// LOCKED) and the RenditionRequests_Notify trigger, on PostgreSQL (RENDER-1). The SQLite tests cover
// the rest of the repository. The tests of this class share one database and run one after another,
// so each starts by removing the requests of the one before.
public sealed class RenditionRequestTests
{
  private const string WorkerA = "host-a/1";
  private const string WorkerB = "host-b/1";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);
  private static readonly TimeSpan WakeLimit = TimeSpan.FromSeconds(5);
  private static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

  private const string LockOneRowSql = """
    SELECT 1 FROM "RenditionRequests" WHERE "SourceFileId" = @file AND "Kind" = @kind FOR UPDATE
    """;

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly RecordingLogger<PostgresNotifySignal> _logger = new();

  public RenditionRequestTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task AddIfMissingAsync_ManyAtOnceForOneRendition_AddsOneRow()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    Identity file = await AddSourceFileAsync(database, ct);

    await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => AddAsync(database, file, 0, RenditionKind.Thumbnail, ct), ct)));
    await AddAsync(database, file, 0, RenditionKind.Page, ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<RenditionKind> kinds = await context.RenditionRequests.Where(r => r.SourceFileId == file).Select(r => r.Kind).ToListAsync(ct);
      Assert.Equal([RenditionKind.Thumbnail, RenditionKind.Page], kinds.Order());
    }
  }

  [ContainerFact]
  public async Task ClaimAsync_RequestsOfTwoFiles_TakesEveryDueRequestOfTheFileDueFirst()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    Identity first = await AddSourceFileAsync(database, ct);
    Identity second = await AddSourceFileAsync(database, ct);
    await AddAsync(database, first, 2, RenditionKind.Page, ct);
    _time.Advance(TimeSpan.FromSeconds(1));
    await AddAsync(database, second, 0, RenditionKind.Thumbnail, ct);
    await AddAsync(database, first, 0, RenditionKind.Thumbnail, ct);
    _time.Advance(TimeSpan.FromSeconds(1));

    IReadOnlyList<RenditionRequest> claimed = await ClaimAsync(database, WorkerA, ct);
    IReadOnlyList<RenditionRequest> next = await ClaimAsync(database, WorkerB, ct);
    IReadOnlyList<RenditionRequest> none = await ClaimAsync(database, WorkerB, ct);

    Assert.Equal([(first, 0, RenditionKind.Thumbnail), (first, 2, RenditionKind.Page)], claimed.Select(r => (r.SourceFileId, r.SourceIndex, r.Kind)));
    Assert.All(claimed, r => Assert.Equal((WorkerA, (_time.GetUtcNow() + Lease).UtcDateTime), (r.LeaseOwner, r.LeaseUntil)));
    Assert.Equal([(second, 0, RenditionKind.Thumbnail)], next.Select(r => (r.SourceFileId, r.SourceIndex, r.Kind)));
    Assert.Empty(none);
  }

  [ContainerFact]
  public async Task ClaimAsync_ManyWorkersAtOnce_NeverHoldTheSameRequest()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    const int FileCount = 12;
    for (int i = 0; i < FileCount; i++)
    {
      Identity file = await AddSourceFileAsync(database, ct);
      await AddAsync(database, file, 0, RenditionKind.Thumbnail, ct);
      await AddAsync(database, file, 1, RenditionKind.Page, ct);
    }

    _time.Advance(TimeSpan.FromSeconds(1));
    ConcurrentBag<(Identity File, int Index, RenditionKind Kind)> claimed = [];

    await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(
      async () =>
      {
        while (await ClaimAsync(database, "host-" + worker, ct) is { Count: > 0 } requests)
        {
          foreach (RenditionRequest request in requests)
          {
            claimed.Add((request.SourceFileId, request.SourceIndex, request.Kind));
          }
        }
      },
      ct)));

    Assert.Equal(FileCount * 2, claimed.Count);
    Assert.Equal(FileCount * 2, claimed.Distinct().Count());
  }

  [ContainerFact]
  public async Task ClaimAsync_AnotherClaimHoldsOneRowOfTheFile_TakesTheOtherRowsWithoutWaiting()
  {
    // ISSUE-14: two claims could pick different rows of one file; each then waited for the other's row (40P01).
    // Here another transaction holds the file's thumbnail row, as a claim that picked it does mid-statement.
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    Identity file = await AddSourceFileAsync(database, ct);
    await AddAsync(database, file, 0, RenditionKind.Thumbnail, ct);
    await AddAsync(database, file, 1, RenditionKind.Page, ct);
    _time.Advance(TimeSpan.FromSeconds(1));

    await using (NpgsqlConnection holder = await database.OpenConnectionAsync(ct))
    await using (NpgsqlTransaction transaction = await holder.BeginTransactionAsync(ct))
    {
      await using (NpgsqlCommand lockRow = new(LockOneRowSql, holder, transaction))
      {
        lockRow.Parameters.AddWithValue("file", file.Value);
        lockRow.Parameters.AddWithValue("kind", nameof(RenditionKind.Thumbnail));
        Assert.Equal(1, await lockRow.ExecuteScalarAsync(ct)); // The row exists and is now locked.
      }

      using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
      {
        limit.CancelAfter(WakeLimit);
        IReadOnlyList<RenditionRequest> claimed = await ClaimAsync(database, WorkerB, limit.Token);

        Assert.Equal([(file, 1, RenditionKind.Page)], claimed.Select(r => (r.SourceFileId, r.SourceIndex, r.Kind)));
      }

      await transaction.RollbackAsync(ct);
    }

    IReadOnlyList<RenditionRequest> rest = await ClaimAsync(database, WorkerA, ct);
    Assert.Equal([(file, 0, RenditionKind.Thumbnail)], rest.Select(r => (r.SourceFileId, r.SourceIndex, r.Kind)));
  }

  [ContainerFact]
  public async Task ClaimAsync_LeaseExpired_AnotherWorkerTakesTheRequestsAndOnlyItCanComplete()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    Identity file = await AddSourceFileAsync(database, ct);
    await AddAsync(database, file, 0, RenditionKind.Thumbnail, ct);
    _time.Advance(TimeSpan.FromSeconds(1));
    Assert.Single(await ClaimAsync(database, WorkerA, ct));
    Assert.Empty(await ClaimAsync(database, WorkerB, ct));

    _time.Advance(Lease + TimeSpan.FromSeconds(1));
    IReadOnlyList<RenditionRequest> taken = await ClaimAsync(database, WorkerB, ct);

    Assert.Equal(WorkerB, Assert.Single(taken).LeaseOwner);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      RenditionRequestRepository repository = new(context, _time);
      Assert.Equal(0, await repository.CompleteAsync(file, WorkerA, ct));
      Assert.Equal(1, await repository.CompleteAsync(file, WorkerB, ct));
      Assert.False(await context.RenditionRequests.AnyAsync(ct));
    }
  }

  [ContainerFact]
  public async Task Trigger_RequestAdded_NotifiesAListeningProcessingWorker()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await CleanDatabaseAsync(ct);
    Identity file = await AddSourceFileAsync(database, ct);
    string connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString) { ApplicationName = "rendering-listener" }.ConnectionString;
    await using (NpgsqlDataSource dataSource = PostgresNotifySignal.CreateDataSource(connectionString))
    {
      PostgresNotifySignal signal = new(NotifyChannel.Processing, dataSource, new OutboxSignalLatch(_time), _time, _logger);
      using (OutboxSignalListener listener = new(signal))
      {
        await listener.StartAsync(ct);
        Assert.True(await Poll.UntilAsync(() => Task.FromResult(_logger.HasLogged("Listening for notifications on scrinium_ingestion+scrinium_rendering")), TimeSpan.FromSeconds(30), ct));
        Assert.True(await Poll.UntilAsync(() => signal.WaitAsync(TimeSpan.Zero, ct), WakeLimit, ct));

        Task<bool> wait = signal.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Stopwatch elapsed = Stopwatch.StartNew();
        await AddAsync(database, file, 0, RenditionKind.Thumbnail, ct);

        Assert.Same(wait, await Task.WhenAny(wait, Task.Delay(WakeLimit, ct)));
        Assert.True(await wait);
        Assert.True(elapsed.Elapsed < WakeLimit);
        await listener.StopAsync(ct);
      }
    }
  }

  private async Task<PostgresTestDatabase> CleanDatabaseAsync(CancellationToken ct)
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.RenditionRequests.ExecuteDeleteAsync(ct);
    }

    return database;
  }

  private static async Task<Identity> AddSourceFileAsync(PostgresTestDatabase database, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "a.pdf", ContentTypes.Pdf, 10, Convert.ToHexStringLower(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray()));
      context.SourceFiles.Add(file);
      await context.SaveChangesAsync(ct);
      return file.Id;
    }
  }

  private async Task AddAsync(PostgresTestDatabase database, Identity file, int index, RenditionKind kind, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await new RenditionRequestRepository(context, _time).AddIfMissingAsync(file, index, kind, ct);
    }
  }

  private async Task<IReadOnlyList<RenditionRequest>> ClaimAsync(PostgresTestDatabase database, string worker, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      return await new RenditionRequestRepository(context, _time).ClaimAsync(worker, Lease, ct);
    }
  }
}