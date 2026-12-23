using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Health;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Audit;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// ADMIN-1 slice 3 on SQLite. The retry SQL and its NOTIFY on PostgreSQL are covered by DeadLetterRetryTests in tests/Scrinium.Containers.Tests.
public sealed class OutboxAdminRepositoryTests : IDisposable
{
  private const string Consumer = OutboxSubscriptions.SearchIndexer;
  private static readonly DateTime Now = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);

  private readonly SqliteTestDatabase _database = new();
  private readonly OutboxAdminRepository _repository;

  public OutboxAdminRepositoryTests()
  {
    _repository = new OutboxAdminRepository(_database.Context);
  }

  public void Dispose() => _database.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task GetConsumersAsync_MixedDeliveries_CountsPendingDeadOldestAndProcessedLastHour()
  {
    await AddAsync(Now.AddMinutes(-30), attempts: 1);
    await AddAsync(Now.AddMinutes(-10));
    await AddAsync(Now.AddDays(-1), attempts: OutboxDispatcher.MaxAttempts);
    await AddAsync(Now.AddMinutes(-50), processedAt: Now.AddMinutes(-20));
    await AddAsync(Now.AddHours(-3), processedAt: Now.AddHours(-2));

    OutboxConsumerStatus status = Assert.Single(await _repository.GetConsumersAsync([Consumer], Now.AddHours(-1), Ct));

    Assert.Equal(new OutboxConsumerStatus(Consumer, 2, 1, Now.AddMinutes(-30), 1), status);
  }

  [Fact]
  public async Task GetConsumersAsync_NoDeliveries_ReportsZeros()
  {
    Assert.Equal(new OutboxConsumerStatus(Consumer, 0, 0, null, 0), Assert.Single(await _repository.GetConsumersAsync([Consumer], Now, Ct)));
  }

  [Fact]
  public async Task ListDeadLettersAsync_DeadOnly_OldestFirstWithTheSheetAndBundle()
  {
    Identity sheet = Identity.FromGuid(Guid.NewGuid());
    Identity bundle = Identity.FromGuid(Guid.NewGuid());
    Identity newer = await AddAsync(Now.AddMinutes(-1), attempts: OutboxDispatcher.MaxAttempts, error: "late");
    Identity older = await AddAsync(Now.AddMinutes(-5), attempts: OutboxDispatcher.MaxAttempts, error: "early", payload: OutboxPayload.ForSheet(sheet, bundle));
    await AddAsync(Now.AddMinutes(-9), attempts: 2);

    IReadOnlyList<DeadLetter> dead = await _repository.ListDeadLettersAsync(Ct);

    Assert.Equal([older, newer], dead.Select(d => d.MessageId));
    Assert.Equal((sheet, bundle, "early", OutboxDispatcher.MaxAttempts, Now.AddMinutes(-5)), (dead[0].EntityId, dead[0].BundleId, dead[0].Error, dead[0].Attempts, dead[0].CreatedAt));
  }

  [Fact]
  public async Task RetryDeadLettersAsync_Named_ResetsOnlyThoseStillDead()
  {
    Identity dead = await AddAsync(Now, attempts: OutboxDispatcher.MaxAttempts);
    Identity otherDead = await AddAsync(Now, attempts: OutboxDispatcher.MaxAttempts);
    Identity live = await AddAsync(Now, attempts: 2);

    int retried = await _repository.RetryDeadLettersAsync([new DeadLetterKey(dead, Consumer), new DeadLetterKey(live, Consumer)], Ct);

    Assert.Equal(1, retried);
    Assert.Equal((0, null), await StateAsync(dead));
    Assert.Equal(OutboxDispatcher.MaxAttempts, (await StateAsync(otherDead)).Attempts);
    Assert.Equal(2, (await StateAsync(live)).Attempts);
  }

  [Fact]
  public async Task RetryDeadLettersAsync_Empty_RetriesNothing()
  {
    Assert.Equal(0, await _repository.RetryDeadLettersAsync([], Ct));
  }

  [Theory]
  [InlineData("all", 3)]
  [InlineData("group", 2)]
  [InlineData("ids", 1)]
  public async Task DeadLetterRetryService_Selection_RetriesItAndWritesTheEventWithTheActor(string chosenBy, int expected)
  {
    Identity first = await AddAsync(Now, attempts: OutboxDispatcher.MaxAttempts, error: "Timeout after 10 ms");
    await AddAsync(Now, attempts: OutboxDispatcher.MaxAttempts, error: "Timeout after 20 ms");
    await AddAsync(Now, attempts: OutboxDispatcher.MaxAttempts, error: "Refused");
    DeadLetterSelection selection = chosenBy switch
    {
      "all" => DeadLetterSelection.All,
      "group" => DeadLetterSelection.InGroup("Timeout after <n> ms"),
      _ => DeadLetterSelection.Of([new DeadLetterKey(first, Consumer)]),
    };
    DeadLetterRetryService service = new(
      _database.Context,
      _repository,
      new AdminEventWriter(_database.Context, new SequentialIdGenerator(), TestActors.PersonOrigin, new FakeTimeProvider(Now)));

    int retried = await service.RetryAsync(selection, Ct);

    Assert.Equal(expected, retried);
    OutboxMessage recorded = await _database.Context.OutboxMessages.AsNoTracking().SingleAsync(m => m.Type == OutboxMessageTypes.OutboxDeliveriesRetried, Ct);
    Assert.Equal(OutboxPayload.For(new DeadLettersRetried(expected, chosenBy, selection.Group)), recorded.Payload);
    TestActors.AssertRecorded(TestActors.Person, Now, recorded);
  }

  private async Task<Identity> AddAsync(DateTime createdAt, int attempts = 0, DateTime? processedAt = null, string? error = null, string? payload = null)
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());
    OutboxMessage message = new(id, OutboxMessageTypes.SheetIndexed, payload ?? OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), createdAt, TestActors.System, createdAt);
    _database.Context.OutboxMessages.Add(message);
    await _database.Context.SaveChangesAsync(Ct);
    await _database.Context.OutboxDeliveries
      .Where(d => d.MessageId == id)
      .ExecuteUpdateAsync(
        s => s
          .SetProperty(d => d.Attempts, attempts)
          .SetProperty(d => d.ProcessedAt, processedAt)
          .SetProperty(d => d.LastError, error)
          .SetProperty(d => d.LockedBy, attempts > 0 ? "old-worker" : null),
        Ct);
    return id;
  }

  private async Task<(int Attempts, string? LockedBy)> StateAsync(Identity id)
  {
    OutboxDelivery delivery = await _database.Context.OutboxDeliveries.AsNoTracking().SingleAsync(d => d.MessageId == id, Ct);
    return (delivery.Attempts, delivery.LockedBy);
  }
}