using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Containers.Tests;

// OutboxRetention's chunked ExecuteDelete and the cascade to deliveries, as Npgsql translates them.
// The tests share a database; each looks only at its own events, and none expects another's to stay.
public sealed class OutboxRetentionTests
{
  private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
  private static readonly DateTime Old = Now.UtcDateTime - Retention - TimeSpan.FromDays(1);

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly string _consumer = OutboxTestData.NewConsumer();

  public OutboxRetentionTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task RunAsync_OldEventWithEveryDeliveryProcessed_DeletesItAndItsDeliveries()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    OutboxMessage message = (await OutboxTestData.AddAsync(database, _consumer, [Old], ct))[0];
    await SetDeliveryAsync(database, message.Id, attempts: 0, processed: true, ct);

    await RunAsync(database, ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.False(await context.OutboxMessages.AnyAsync(m => m.Id == message.Id, ct));
      Assert.False(await context.OutboxDeliveries.AnyAsync(d => d.MessageId == message.Id, ct));
    }
  }

  [ContainerFact]
  public async Task RunAsync_OldEventWithAPendingOrDeadDelivery_KeepsIt()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Old, Old], ct);
    await SetDeliveryAsync(database, messages[1].Id, attempts: OutboxDispatcher.MaxAttempts, processed: false, ct);

    OutboxRetentionResult result = await RunAsync(database, ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.Equal(2, await context.OutboxMessages.CountAsync(m => m.Id == messages[0].Id || m.Id == messages[1].Id, ct));
    }

    Assert.True(result.DeadLetters >= 1);
  }

  [ContainerFact]
  public async Task RunAsync_RecentProcessedEvent_KeepsIt()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    OutboxMessage message = (await OutboxTestData.AddAsync(database, _consumer, [Now.UtcDateTime.AddDays(-1)], ct))[0];
    await SetDeliveryAsync(database, message.Id, attempts: 0, processed: true, ct);

    await RunAsync(database, ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.True(await context.OutboxMessages.AnyAsync(m => m.Id == message.Id, ct));
    }
  }

  private async Task<OutboxRetentionResult> RunAsync(PostgresTestDatabase database, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      OutboxRetention retention = new(context, _time, Options.Create(new OutboxOptions { Retention = Retention }));
      return await retention.RunAsync(ct);
    }
  }

  private static async Task SetDeliveryAsync(PostgresTestDatabase database, Identity messageId, int attempts, bool processed, CancellationToken ct)
  {
    DateTime? processedAt = processed ? Now.UtcDateTime : null;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.OutboxDeliveries
        .Where(d => d.MessageId == messageId)
        .ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, attempts).SetProperty(d => d.ProcessedAt, processedAt), ct);
    }
  }
}