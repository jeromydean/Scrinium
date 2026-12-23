using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Ingestion.Tests;

// Lives here because this project already has the SQLite provider. Deliveries are deleted by the
// cascading foreign key, which SQLite enforces as PostgreSQL does.
public sealed class OutboxRetentionTests : IDisposable
{
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
  private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
  private static readonly DateTime Old = Now.UtcDateTime - Retention - TimeSpan.FromHours(1);
  private static readonly DateTime Recent = Now.UtcDateTime - TimeSpan.FromDays(1);

  private readonly SqliteTestDatabase _database = new();
  private readonly OutboxRetention _retention;

  public OutboxRetentionTests()
  {
    _retention = new OutboxRetention(
      _database.Context,
      new FakeTimeProvider(Now),
      Options.Create(new OutboxOptions { Retention = Retention }));
  }

  [Fact]
  public async Task RunAsync_OldFullyProcessedEvent_DeletesItWithItsDeliveries()
  {
    Identity id = await AddAsync(Old, DeliveryState.Processed);

    OutboxRetentionResult result = await _retention.RunAsync(TestContext.Current.CancellationToken);

    Assert.Equal(1, result.DeletedEvents);
    Assert.False(await _database.Context.OutboxMessages.AnyAsync(m => m.Id == id, TestContext.Current.CancellationToken));
    Assert.False(await _database.Context.OutboxDeliveries.AnyAsync(d => d.MessageId == id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RunAsync_RecentProcessedEvent_KeepsIt()
  {
    Identity id = await AddAsync(Recent, DeliveryState.Processed);

    OutboxRetentionResult result = await _retention.RunAsync(TestContext.Current.CancellationToken);

    Assert.Equal(0, result.DeletedEvents);
    Assert.True(await _database.Context.OutboxMessages.AnyAsync(m => m.Id == id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RunAsync_OldEventWithOneUnprocessedDelivery_KeepsIt()
  {
    // Two consumers: one finished, one still pending.
    OutboxSubscriptions subscriptions = new(new Dictionary<string, IReadOnlyList<string>>
    {
      [OutboxMessageTypes.SheetIndexed] = [OutboxSubscriptions.SearchIndexer, "audit"],
    });
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), Old, TestActors.System, Old, subscriptions);
    await SaveAsync(message, Old);
    await _database.Context.OutboxDeliveries
      .Where(d => d.MessageId == message.Id && d.Consumer == OutboxSubscriptions.SearchIndexer)
      .ExecuteUpdateAsync(s => s.SetProperty(d => d.ProcessedAt, (DateTime?)Old), TestContext.Current.CancellationToken);

    OutboxRetentionResult result = await _retention.RunAsync(TestContext.Current.CancellationToken);

    Assert.Equal(0, result.DeletedEvents);
    Assert.Equal(2, await _database.Context.OutboxDeliveries.CountAsync(d => d.MessageId == message.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RunAsync_OldDeadLetteredEvent_KeepsItAndCountsIt()
  {
    Identity dead = await AddAsync(Old, DeliveryState.Dead);
    await AddAsync(Old, DeliveryState.Failing);

    OutboxRetentionResult result = await _retention.RunAsync(TestContext.Current.CancellationToken);

    Assert.Equal(0, result.DeletedEvents);
    Assert.Equal(1, result.DeadLetters);
    Assert.True(await _database.Context.OutboxMessages.AnyAsync(m => m.Id == dead, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RunAsync_NoEvents_DeletesAndCountsNothing()
  {
    OutboxRetentionResult result = await _retention.RunAsync(TestContext.Current.CancellationToken);

    Assert.Equal(new OutboxRetentionResult(0, 0), result);
  }

  [Fact]
  public async Task RunAsync_MoreThanOneChunk_DeletesEveryOldProcessedEvent()
  {
    int count = OutboxRetention.ChunkSize + 5;
    List<OutboxMessage> messages = Enumerable.Range(0, count)
      .Select(_ => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), Old, TestActors.System, Old))
      .ToList();
    _database.Context.OutboxMessages.AddRange(messages);
    await _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
    await AgeAllAsync(Old);
    await _database.Context.OutboxDeliveries
      .ExecuteUpdateAsync(s => s.SetProperty(d => d.ProcessedAt, (DateTime?)Old), TestContext.Current.CancellationToken);
    Identity kept = await AddAsync(Recent, DeliveryState.Processed);

    OutboxRetentionResult result = await _retention.RunAsync(TestContext.Current.CancellationToken);

    Assert.Equal(count, result.DeletedEvents);
    Identity remaining = Assert.Single(await _database.Context.OutboxMessages.Select(m => m.Id).ToListAsync(TestContext.Current.CancellationToken));
    Assert.Equal(kept, remaining);
    Assert.Equal(1, await _database.Context.OutboxDeliveries.CountAsync(TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private enum DeliveryState
  {
    Processed,
    Failing,
    Dead,
  }

  private async Task<Identity> AddAsync(DateTime createdAt, DeliveryState state)
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), createdAt, TestActors.System, createdAt);
    await SaveAsync(message, createdAt);

    IQueryable<OutboxDelivery> deliveries = _database.Context.OutboxDeliveries.Where(d => d.MessageId == message.Id);
    CancellationToken ct = TestContext.Current.CancellationToken;
    switch (state)
    {
      case DeliveryState.Processed:
        await deliveries.ExecuteUpdateAsync(s => s.SetProperty(d => d.ProcessedAt, (DateTime?)createdAt), ct);
        break;
      case DeliveryState.Failing:
        await deliveries.ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, OutboxDispatcher.MaxAttempts - 1), ct);
        break;
      case DeliveryState.Dead:
        await deliveries.ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, OutboxDispatcher.MaxAttempts), ct);
        break;
    }

    return message.Id;
  }

  // OutboxMessage stamps the real clock (until ISSUE-5), so tests set the age afterwards.
  private async Task SaveAsync(OutboxMessage message, DateTime createdAt)
  {
    _database.Context.OutboxMessages.Add(message);
    await _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
    await _database.Context.OutboxMessages
      .Where(m => m.Id == message.Id)
      .ExecuteUpdateAsync(s => s.SetProperty(m => m.CreatedAt, createdAt), TestContext.Current.CancellationToken);
  }

  private Task<int> AgeAllAsync(DateTime createdAt) =>
    _database.Context.OutboxMessages
      .ExecuteUpdateAsync(s => s.SetProperty(m => m.CreatedAt, createdAt), TestContext.Current.CancellationToken);
}