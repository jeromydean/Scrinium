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

  /// <summary>Creates an event with a delivery for each consumer in <see cref="OutboxSubscriptions.Default"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="type"/> has no subscription entry.</exception>
  public OutboxMessage(Identity id, string type, string payload)
    : this(id, type, payload, OutboxSubscriptions.Default)
  {
  }

  /// <summary>Creates an event with a delivery for each consumer in <paramref name="subscriptions"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="type"/> has no subscription entry.</exception>
  public OutboxMessage(Identity id, string type, string payload, OutboxSubscriptions subscriptions)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(type);
    ArgumentNullException.ThrowIfNull(payload);
    ArgumentNullException.ThrowIfNull(subscriptions);

    Id = id;
    Type = type;
    Payload = payload;
    CreatedAt = DateTime.UtcNow;

    foreach (string consumer in subscriptions.ConsumersOf(type))
    {
      _deliveries.Add(new OutboxDelivery(id, consumer, CreatedAt));
    }
  }
}