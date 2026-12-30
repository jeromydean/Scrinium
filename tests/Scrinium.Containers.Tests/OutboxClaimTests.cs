using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Health;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// OutboxRepository.ClaimAsync's raw SQL (FOR UPDATE SKIP LOCKED) on PostgreSQL. The SQLite tests in
// Scrinium.Ingestion.Tests cover the rest of the repository by setting locks directly.
public sealed class OutboxClaimTests
{
  private const string WorkerA = "host-a";
  private const string WorkerB = "host-b";
  private const int MaxAttempts = 5;
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly string _consumer = OutboxTestData.NewConsumer();

  public OutboxClaimTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task ClaimAsync_PendingDeliveries_ReturnsTheOldestFirstAndAtMostBatchSize()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    // Saved out of order, so the order comes from CreatedAt, not from insertion.
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-3), Minutes(-5), Minutes(-1), Minutes(-4), Minutes(-2)], ct);

    IReadOnlyList<OutboxMessage> claimed = await ClaimAsync(database, WorkerA, 3, ct);

    Assert.Equal([messages[1].Id, messages[3].Id, messages[0].Id], claimed.Select(m => m.Id));
  }

  [ContainerFact]
  public async Task ClaimAsync_AnotherConsumersDeliveries_ClaimsOnlyTheGivenConsumers()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    string other = OutboxTestData.NewConsumer();
    List<OutboxMessage> mine = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-1)], ct);
    List<OutboxMessage> theirs = await OutboxTestData.AddAsync(database, other, [Minutes(-2)], ct);

    IReadOnlyList<OutboxMessage> claimed = await ClaimAsync(database, WorkerA, 10, ct);

    Assert.Equal(mine[0].Id, Assert.Single(claimed).Id);
    Assert.Null((await OutboxTestData.GetDeliveryAsync(database, theirs[0].Id, other, ct)).LockedBy);
  }

  [ContainerFact]
  public async Task ClaimAsync_ProcessedDelivery_IsSkipped()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-2), Minutes(-1)], ct);
    DateTime? processedAt = Minutes(-1);
    await UpdateDeliveryAsync(database, messages[0].Id, d => d.SetProperty(x => x.ProcessedAt, processedAt), ct);

    IReadOnlyList<OutboxMessage> claimed = await ClaimAsync(database, WorkerA, 10, ct);

    Assert.Equal(messages[1].Id, Assert.Single(claimed).Id);
  }

  [ContainerFact]
  public async Task ClaimAsync_DeliveryAtMaxAttempts_IsSkippedButOneBelowIsClaimed()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-2), Minutes(-1)], ct);
    await UpdateDeliveryAsync(database, messages[0].Id, d => d.SetProperty(x => x.Attempts, MaxAttempts), ct);
    await UpdateDeliveryAsync(database, messages[1].Id, d => d.SetProperty(x => x.Attempts, MaxAttempts - 1), ct);

    IReadOnlyList<OutboxMessage> claimed = await ClaimAsync(database, WorkerA, 10, ct);

    Assert.Equal(messages[1].Id, Assert.Single(claimed).Id);
  }

  [ContainerFact]
  public async Task ClaimAsync_LeaseStillRunning_IsSkippedButOneThatRanOutIsTaken()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-2), Minutes(-1)], ct);
    DateTime? running = Now.UtcDateTime.AddSeconds(30);
    DateTime? ranOut = Now.UtcDateTime.AddSeconds(-1);
    await UpdateDeliveryAsync(database, messages[0].Id, d => d.SetProperty(x => x.LockedBy, WorkerB).SetProperty(x => x.LockedUntil, running), ct);
    await UpdateDeliveryAsync(database, messages[1].Id, d => d.SetProperty(x => x.LockedBy, WorkerB).SetProperty(x => x.LockedUntil, ranOut), ct);

    IReadOnlyList<OutboxMessage> claimed = await ClaimAsync(database, WorkerA, 10, ct);

    Assert.Equal(messages[1].Id, Assert.Single(claimed).Id);
    Assert.Equal(WorkerA, (await OutboxTestData.GetDeliveryAsync(database, messages[1].Id, _consumer, ct)).LockedBy);
    Assert.Equal(WorkerB, (await OutboxTestData.GetDeliveryAsync(database, messages[0].Id, _consumer, ct)).LockedBy);
  }

  [ContainerFact]
  public async Task ClaimAsync_PendingDelivery_SetsLockedByAndLockedUntilNowPlusLease()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-1)], ct);

    await ClaimAsync(database, WorkerA, 10, ct);

    OutboxDelivery delivery = await OutboxTestData.GetDeliveryAsync(database, messages[0].Id, _consumer, ct);
    Assert.Equal(WorkerA, delivery.LockedBy);
    Assert.Equal(Now.UtcDateTime + Lease, delivery.LockedUntil);
    Assert.Null(delivery.ProcessedAt);
  }

  [ContainerFact]
  public async Task ClaimAsync_AnotherClaimHoldsAnOpenTransaction_SkipsItsRowsInsteadOfWaiting()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-4), Minutes(-3), Minutes(-2), Minutes(-1)], ct);

    await using (ScriniumDbContext contextA = database.CreateContext())
    await using (ScriniumDbContext contextB = database.CreateContext())
    await using (IDbContextTransaction transaction = await contextA.Database.BeginTransactionAsync(ct))
    {
      IReadOnlyList<OutboxMessage> claimedByA = await Repository(contextA).ClaimAsync(_consumer, WorkerA, 2, MaxAttempts, Lease, ct);

      // Without SKIP LOCKED, B would block on A's row locks until A commits; fail fast instead.
      using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
      {
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        IReadOnlyList<OutboxMessage> claimedByB = await Repository(contextB).ClaimAsync(_consumer, WorkerB, 10, MaxAttempts, Lease, limit.Token);

        Assert.Equal([messages[0].Id, messages[1].Id], claimedByA.Select(m => m.Id));
        Assert.Equal([messages[2].Id, messages[3].Id], claimedByB.Select(m => m.Id));
      }

      await transaction.CommitAsync(ct);
    }
  }

  [ContainerFact]
  public async Task ClaimAsync_EightConcurrentClaimers_ClaimEveryDeliveryExactlyOnce()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(
      database, _consumer, Enumerable.Range(0, 200).Select(i => Now.UtcDateTime.AddMilliseconds(-200 + i)), ct);
    ConcurrentBag<(string Worker, Identity MessageId)> claims = new();

    Task[] claimers = Enumerable.Range(0, 8)
      .Select(n => Task.Run(
        async () =>
        {
          string worker = "host-" + n;
          await using (ScriniumDbContext context = database.CreateContext())
          {
            OutboxRepository repository = Repository(context);
            while (true)
            {
              IReadOnlyList<OutboxMessage> batch = await repository.ClaimAsync(_consumer, worker, 30, MaxAttempts, Lease, ct);
              if (batch.Count == 0)
              {
                return;
              }

              foreach (OutboxMessage message in batch)
              {
                claims.Add((worker, message.Id));
              }
            }
          }
        },
        ct))
      .ToArray();
    await Task.WhenAll(claimers);

    Assert.Equal(messages.Count, claims.Count);
    Assert.Equal(messages.Select(m => m.Id).OrderBy(id => id.Value), claims.Select(c => c.MessageId).OrderBy(id => id.Value));
    await using (ScriniumDbContext context = database.CreateContext())
    {
      Dictionary<Identity, string?> lockedBy = await context.OutboxDeliveries
        .AsNoTracking()
        .Where(d => d.Consumer == _consumer)
        .ToDictionaryAsync(d => d.MessageId, d => d.LockedBy, ct);
      Assert.All(claims, c => Assert.Equal(c.Worker, lockedBy[c.MessageId]));
    }
  }

  [ContainerFact]
  public async Task CompleteAsync_AfterAClaim_MarksTheDeliveriesProcessed()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-2), Minutes(-1)], ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      OutboxRepository repository = Repository(context);
      IReadOnlyList<OutboxMessage> claimed = await repository.ClaimAsync(_consumer, WorkerA, 10, MaxAttempts, Lease, ct);

      await repository.CompleteAsync(_consumer, WorkerA, claimed.Select(m => m.Id).ToList(), ct);
    }

    foreach (OutboxMessage message in messages)
    {
      OutboxDelivery delivery = await OutboxTestData.GetDeliveryAsync(database, message.Id, _consumer, ct);
      Assert.Equal(Now.UtcDateTime, delivery.ProcessedAt);
      Assert.Null(delivery.LockedBy);
      Assert.Null(delivery.LockedUntil);
    }
  }

  [ContainerFact]
  public async Task CompleteAsync_LeaseRanOutAndAnotherWorkerClaimed_ChangesNothing()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Minutes(-1)], ct);
    Assert.Single(await ClaimAsync(database, WorkerA, 10, ct));
    _time.Advance(Lease + TimeSpan.FromSeconds(1));
    Assert.Single(await ClaimAsync(database, WorkerB, 10, ct));

    await using (ScriniumDbContext context = database.CreateContext())
    {
      await Repository(context).CompleteAsync(_consumer, WorkerA, [messages[0].Id], ct);
    }

    OutboxDelivery delivery = await OutboxTestData.GetDeliveryAsync(database, messages[0].Id, _consumer, ct);
    Assert.Null(delivery.ProcessedAt);
    Assert.Equal(WorkerB, delivery.LockedBy);
  }

  [ContainerFact]
  public async Task ClaimAsync_FailedDelivery_IsSkippedUntilItsWaitIsOver()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    OutboxMessage message = (await OutboxTestData.AddAsync(database, _consumer, [Minutes(-1)], ct))[0];
    await FailAsync(database, message.Id, 1, ct);

    _time.Advance(IngestionRetry.FirstDelay - TimeSpan.FromSeconds(1));
    Assert.Empty(await ClaimAsync(database, WorkerA, 10, ct));

    _time.Advance(TimeSpan.FromSeconds(1));
    Assert.Equal(message.Id, Assert.Single(await ClaimAsync(database, WorkerA, 10, ct)).Id);
  }

  [ContainerFact]
  public async Task RetryDeadLettersAsync_DeliveryStillWaiting_IsClaimableAtOnce()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    OutboxMessage message = (await OutboxTestData.AddAsync(database, _consumer, [Minutes(-1)], ct))[0];
    await FailAsync(database, message.Id, MaxAttempts, ct);
    Assert.True((await OutboxTestData.GetDeliveryAsync(database, message.Id, _consumer, ct)).NotBefore > _time.GetUtcNow().UtcDateTime);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.Equal(1, await new OutboxAdminRepository(context).RetryDeadLettersAsync([new DeadLetterKey(message.Id, _consumer)], ct));
    }

    Assert.Equal(message.Id, Assert.Single(await ClaimAsync(database, WorkerA, 10, ct)).Id);
  }

  // Claims and fails the delivery this many times, waiting between the attempts but not after the last.
  private async Task FailAsync(PostgresTestDatabase database, Identity messageId, int times, CancellationToken ct)
  {
    for (int i = 0; i < times; i++)
    {
      if (i > 0)
      {
        _time.Advance(IngestionRetry.MaxDelay);
      }

      Assert.Single(await ClaimAsync(database, WorkerA, 10, ct));
      await using (ScriniumDbContext context = database.CreateContext())
      {
        await Repository(context).FailAsync(_consumer, WorkerA, messageId, "synthetic failure", ct);
      }
    }
  }

  private static DateTime Minutes(int offset) => Now.UtcDateTime.AddMinutes(offset);

  private Task<PostgresTestDatabase> DatabaseAsync(CancellationToken ct) => _postgres.DatabaseForAsync(GetType(), ct);

  private OutboxRepository Repository(ScriniumDbContext context) => new(context, new UuidV7IdGenerator(_time), _time);

  private async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(PostgresTestDatabase database, string worker, int batchSize, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      return await Repository(context).ClaimAsync(_consumer, worker, batchSize, MaxAttempts, Lease, ct);
    }
  }

  private async Task UpdateDeliveryAsync(
    PostgresTestDatabase database,
    Identity messageId,
    Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<OutboxDelivery>> setters,
    CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.OutboxDeliveries
        .Where(d => d.MessageId == messageId && d.Consumer == _consumer)
        .ExecuteUpdateAsync(setters, ct);
    }
  }
}