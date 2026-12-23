using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// Lives here because this project already has the SQLite provider (see PLAN.md). ClaimAsync's SQL
// (FOR UPDATE SKIP LOCKED) is PostgreSQL only; these tests stand in for a claim by setting the lock
// directly. The claim itself, SKIP LOCKED and the lease check on PostgreSQL are covered by
// OutboxClaimTests in tests/Scrinium.Containers.Tests (docker/container-tests.ps1).
public sealed class OutboxRepositoryTests : IDisposable
{
  private const string Consumer = OutboxSubscriptions.SearchIndexer;
  private const string WorkerA = "host-a";
  private const string WorkerB = "host-b";
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly FakeTimeProvider _time = new(Now);
  private readonly SequentialIdGenerator _ids = new();
  private readonly OutboxRepository _repository;

  public OutboxRepositoryTests()
  {
    _repository = new OutboxRepository(_database.Context, _ids, _time);
  }

  [Fact]
  public async Task AddAsync_Message_SavesItsDeliveriesWithIt()
  {
    OutboxMessage message = await AddAsync();

    OutboxDelivery saved = await GetDeliveryAsync(message.Id);
    Assert.Equal(Consumer, saved.Consumer);
    Assert.Equal(0, saved.Attempts);
    Assert.Null(saved.ProcessedAt);
    Assert.Null(saved.LockedBy);
  }

  [Fact]
  public async Task CompleteAsync_WorkerHoldsLease_SetsProcessedAtAndClearsLock()
  {
    OutboxMessage message = await AddAsync();
    await LockAsync(message.Id, WorkerA);

    await _repository.CompleteAsync(Consumer, WorkerA, [message.Id], TestContext.Current.CancellationToken);

    OutboxDelivery delivery = await GetDeliveryAsync(message.Id);
    Assert.Equal(Now.UtcDateTime, delivery.ProcessedAt);
    Assert.Null(delivery.LockedBy);
    Assert.Null(delivery.LockedUntil);
  }

  [Fact]
  public async Task CompleteAsync_AnotherWorkersId_ChangesNothing()
  {
    OutboxMessage message = await AddAsync();
    await LockAsync(message.Id, WorkerA);

    await _repository.CompleteAsync(Consumer, WorkerB, [message.Id], TestContext.Current.CancellationToken);

    OutboxDelivery delivery = await GetDeliveryAsync(message.Id);
    Assert.Null(delivery.ProcessedAt);
    Assert.Equal(WorkerA, delivery.LockedBy);
  }

  [Fact]
  public async Task CompleteAsync_StaleWorkerAfterLeaseWasRetaken_ChangesNothing()
  {
    OutboxMessage message = await AddAsync();
    await LockAsync(message.Id, WorkerA);
    // A's lease ran out and B claimed the delivery.
    await LockAsync(message.Id, WorkerB);

    await _repository.CompleteAsync(Consumer, WorkerA, [message.Id], TestContext.Current.CancellationToken);

    OutboxDelivery delivery = await GetDeliveryAsync(message.Id);
    Assert.Null(delivery.ProcessedAt);
    Assert.Equal(WorkerB, delivery.LockedBy);
  }

  [Fact]
  public async Task CompleteAsync_SeveralIds_CompletesOnlyThoseHeldByTheWorker()
  {
    OutboxMessage mine = await AddAsync();
    OutboxMessage theirs = await AddAsync();
    await LockAsync(mine.Id, WorkerA);
    await LockAsync(theirs.Id, WorkerB);

    await _repository.CompleteAsync(Consumer, WorkerA, [mine.Id, theirs.Id], TestContext.Current.CancellationToken);

    Assert.NotNull((await GetDeliveryAsync(mine.Id)).ProcessedAt);
    Assert.Null((await GetDeliveryAsync(theirs.Id)).ProcessedAt);
  }

  [Fact]
  public async Task CompleteAsync_NoIds_ChangesNothing()
  {
    OutboxMessage message = await AddAsync();
    await LockAsync(message.Id, WorkerA);

    await _repository.CompleteAsync(Consumer, WorkerA, [], TestContext.Current.CancellationToken);

    Assert.Null((await GetDeliveryAsync(message.Id)).ProcessedAt);
  }

  [Fact]
  public async Task FailAsync_WorkerHoldsLease_IncrementsAttemptsStoresErrorAndClearsLock()
  {
    OutboxMessage message = await AddAsync();
    await LockAsync(message.Id, WorkerA);

    int? attempts = await _repository.FailAsync(Consumer, WorkerA, message.Id, "boom", TestContext.Current.CancellationToken);

    Assert.Equal(1, attempts);
    OutboxDelivery delivery = await GetDeliveryAsync(message.Id);
    Assert.Equal(1, delivery.Attempts);
    Assert.Equal("boom", delivery.LastError);
    Assert.Null(delivery.LockedBy);
    Assert.Null(delivery.LockedUntil);
    Assert.Null(delivery.ProcessedAt);
  }

  [Fact]
  public async Task FailAsync_SecondFailure_ReturnsTwoAndKeepsLatestError()
  {
    OutboxMessage message = await AddAsync();
    await LockAsync(message.Id, WorkerA);
    await _repository.FailAsync(Consumer, WorkerA, message.Id, "first", TestContext.Current.CancellationToken);
    await LockAsync(message.Id, WorkerB);

    int? attempts = await _repository.FailAsync(Consumer, WorkerB, message.Id, "second", TestContext.Current.CancellationToken);

    Assert.Equal(2, attempts);
    Assert.Equal("second", (await GetDeliveryAsync(message.Id)).LastError);
  }

  [Fact]
  public async Task FailAsync_LongError_TruncatesToMaxLength()
  {
    OutboxMessage message = await AddAsync();
    await LockAsync(message.Id, WorkerA);

    await _repository.FailAsync(Consumer, WorkerA, message.Id, new string('x', OutboxDelivery.MaxErrorLength + 10), TestContext.Current.CancellationToken);

    Assert.Equal(OutboxDelivery.MaxErrorLength, (await GetDeliveryAsync(message.Id)).LastError?.Length);
  }

  [Fact]
  public async Task FailAsync_AnotherWorkersId_ReturnsNullAndChangesNothing()
  {
    OutboxMessage message = await AddAsync();
    await LockAsync(message.Id, WorkerA);

    int? attempts = await _repository.FailAsync(Consumer, WorkerB, message.Id, "boom", TestContext.Current.CancellationToken);

    Assert.Null(attempts);
    OutboxDelivery delivery = await GetDeliveryAsync(message.Id);
    Assert.Equal(0, delivery.Attempts);
    Assert.Null(delivery.LastError);
    Assert.Equal(WorkerA, delivery.LockedBy);
  }

  [Theory]
  [InlineData(0, 5)]
  [InlineData(10, 0)]
  public async Task ClaimAsync_BatchSizeOrMaxAttemptsNotPositive_ThrowsArgumentOutOfRangeException(int batchSize, int maxAttempts)
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
      () => _repository.ClaimAsync(Consumer, WorkerA, batchSize, maxAttempts, TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ClaimAsync_ZeroLease_ThrowsArgumentOutOfRangeException()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
      () => _repository.ClaimAsync(Consumer, WorkerA, 10, 5, TimeSpan.Zero, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddIndexMessagesForAllAsync_AcrossSeveralBatches_QueuesOneEventPerBundleAndPerSheet()
  {
    (Identity bundleId, List<Identity> sheetIds) = AddBundleWithSheets(4);

    int queued = await _repository.AddIndexMessagesForAllAsync(2, TestActors.System, TestContext.Current.CancellationToken);

    Assert.Equal(5, queued);
    List<OutboxMessage> messages = _database.Context.OutboxMessages.ToList();
    OutboxMessage bundleEvent = Assert.Single(messages, m => m.Type == OutboxMessageTypes.BundleIndexed);
    Assert.Equal(OutboxPayload.ForEntity(bundleId), bundleEvent.Payload);
    List<string> sheetPayloads = messages.Where(m => m.Type == OutboxMessageTypes.SheetIndexed).Select(m => m.Payload).ToList();
    Assert.Equal(sheetIds.Select(id => OutboxPayload.ForSheet(id, bundleId)).Order(), sheetPayloads.Order());
  }

  [Fact]
  public async Task AddIndexMessagesForAllAsync_AcrossSeveralBatches_SavesASearchIndexerDeliveryPerMessage()
  {
    AddBundleWithSheets(4);

    await _repository.AddIndexMessagesForAllAsync(2, TestActors.System, TestContext.Current.CancellationToken);

    List<OutboxDelivery> deliveries = await _database.Context.OutboxDeliveries.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(5, deliveries.Count);
    Assert.All(deliveries, d => Assert.Equal(Consumer, d.Consumer));
    Assert.Equal(5, deliveries.Select(d => d.MessageId).Distinct().Count());
  }

  [Fact]
  public async Task AddIndexMessagesForAllAsync_AcrossSeveralBatches_TakesIdsFromTheGeneratorTimeFromTheClockAndTheGivenActor()
  {
    AddBundleWithSheets(2);

    await _repository.AddIndexMessagesForAllAsync(2, TestActors.System, TestContext.Current.CancellationToken);

    List<OutboxMessage> messages = await _database.Context.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      [SequentialIdGenerator.Expected(1), SequentialIdGenerator.Expected(2), SequentialIdGenerator.Expected(3)],
      messages.Select(m => m.Id).OrderBy(id => id.Value));
    Assert.All(messages, m => Assert.Equal(Now.UtcDateTime, m.CreatedAt));
    Assert.All(messages, m => TestActors.AssertRecorded(TestActors.System, Now, m));
  }

  [Fact]
  public async Task AddIndexMessagesForAllAsync_NothingStored_QueuesNothing()
  {
    int queued = await _repository.AddIndexMessagesForAllAsync(1000, TestActors.System, TestContext.Current.CancellationToken);

    Assert.Equal(0, queued);
    Assert.Empty(_database.Context.OutboxMessages);
    Assert.Empty(_database.Context.OutboxDeliveries);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public async Task AddIndexMessagesForAllAsync_BatchSizeNotPositive_ThrowsArgumentOutOfRangeException(int batchSize)
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
      () => _repository.AddIndexMessagesForAllAsync(batchSize, TestActors.System, TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private async Task<OutboxMessage> AddAsync()
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), Now.UtcDateTime, TestActors.System, Now.UtcDateTime);
    await _repository.AddAsync(message, TestContext.Current.CancellationToken);
    return message;
  }

  // What a claim does to a delivery: lock it for a worker until the lease runs out.
  private async Task LockAsync(Identity messageId, string worker)
  {
    DateTime? until = Now.UtcDateTime.AddMinutes(2);
    await _database.Context.OutboxDeliveries
      .Where(d => d.MessageId == messageId)
      .ExecuteUpdateAsync(s => s.SetProperty(d => d.LockedBy, worker).SetProperty(d => d.LockedUntil, until), TestContext.Current.CancellationToken);
  }

  private Task<OutboxDelivery> GetDeliveryAsync(Identity messageId) =>
    _database.Context.OutboxDeliveries.AsNoTracking().SingleAsync(d => d.MessageId == messageId, TestContext.Current.CancellationToken);

  private (Identity BundleId, List<Identity> SheetIds) AddBundleWithSheets(int count)
  {
    SourceFile sourceFile = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), count);
    _database.Context.SourceFiles.Add(sourceFile);
    DateTimeOffset uploadedAt = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, uploadedAt, TestPrincipals.Alice);
    _database.Context.Bundles.Add(bundle);
    long position = SheetPositions.First;
    for (int i = 0; i < count; i++)
    {
      _database.Context.Sheets.Add(Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, sourceFile.Id, i, uploadedAt, TestPrincipals.Alice));
      position = SheetPositions.After(position);
    }

    _database.Context.SaveChanges();
    return (bundle.Id, _database.Context.Sheets.Select(s => s.Id).ToList());
  }
}