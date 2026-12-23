using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Containers.Tests;

/// <summary>
/// Outbox rows for tests that share a database: each test uses its own consumer name, so a claim or
/// count never sees another test's deliveries.
/// </summary>
public static class OutboxTestData
{
  /// <summary>A consumer name no other test uses.</summary>
  public static string NewConsumer() => "test-" + Guid.NewGuid().ToString("N");

  /// <summary>Saves one <see cref="OutboxMessageTypes.SheetIndexed"/> event per creation time, each with one delivery to <paramref name="consumer"/>.</summary>
  /// <returns>The saved events, in the order of <paramref name="createdAts"/>.</returns>
  public static async Task<List<OutboxMessage>> AddAsync(PostgresTestDatabase database, string consumer, IEnumerable<DateTime> createdAts, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(database);
    ArgumentNullException.ThrowIfNull(createdAts);

    OutboxSubscriptions subscriptions = new(new Dictionary<string, IReadOnlyList<string>>
    {
      [OutboxMessageTypes.SheetIndexed] = [consumer],
    });
    List<OutboxMessage> messages = createdAts
      .Select(createdAt => new OutboxMessage(
        Identity.FromGuid(Guid.NewGuid()),
        OutboxMessageTypes.SheetIndexed,
        OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())),
        createdAt,
        TestActors.System, createdAt,
        subscriptions))
      .ToList();

    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.OutboxMessages.AddRangeAsync(messages, ct);
      await context.SaveChangesAsync(ct);
    }

    return messages;
  }

  /// <summary>Reads the delivery of <paramref name="messageId"/> to <paramref name="consumer"/>.</summary>
  public static async Task<OutboxDelivery> GetDeliveryAsync(PostgresTestDatabase database, Identity messageId, string consumer, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(database);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      return await context.OutboxDeliveries.AsNoTracking().SingleAsync(d => d.MessageId == messageId && d.Consumer == consumer, ct);
    }
  }
}