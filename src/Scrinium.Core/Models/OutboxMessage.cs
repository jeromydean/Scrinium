using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// An immutable event written in the same transaction as the data it describes. Each subscribed
/// consumer tracks its own progress on it through an <see cref="OutboxDelivery"/>.
/// </summary>
public class OutboxMessage
{
  private readonly List<OutboxDelivery> _deliveries = new();

  public Identity Id { get; private set; } = default!;
  public string Type { get; private set; } = string.Empty;
  public string Payload { get; private set; } = string.Empty;
  public DateTime CreatedAt { get; private set; }

  /// <summary>One delivery per consumer subscribed to <see cref="Type"/>, saved with the event.</summary>
  public IReadOnlyList<OutboxDelivery> Deliveries => _deliveries;

  protected OutboxMessage() { }

  /// <summary>Creates an event with a delivery for each consumer in <see cref="OutboxSubscriptions.Default"/>, created at the UTC time <paramref name="createdAt"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="type"/> has no subscription entry, or
  /// <paramref name="createdAt"/> is not UTC.</exception>
  public OutboxMessage(Identity id, string type, string payload, DateTime createdAt)
    : this(id, type, payload, createdAt, OutboxSubscriptions.Default)
  {
  }

  /// <summary>Creates an event with a delivery for each consumer in <paramref name="subscriptions"/>, created at the UTC time <paramref name="createdAt"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="type"/> has no subscription entry, or
  /// <paramref name="createdAt"/> is not UTC.</exception>
  public OutboxMessage(Identity id, string type, string payload, DateTime createdAt, OutboxSubscriptions subscriptions)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(type);
    ArgumentNullException.ThrowIfNull(payload);
    ArgumentNullException.ThrowIfNull(subscriptions);
    if (createdAt.Kind != DateTimeKind.Utc)
    {
      // Npgsql rejects a non-UTC value for timestamptz only at save, far from the cause.
      throw new ArgumentException("The creation time must be UTC.", nameof(createdAt));
    }

    Id = id;
    Type = type;
    Payload = payload;
    CreatedAt = createdAt;

    foreach (string consumer in subscriptions.ConsumersOf(type))
    {
      _deliveries.Add(new OutboxDelivery(id, consumer, CreatedAt));
    }
  }
}