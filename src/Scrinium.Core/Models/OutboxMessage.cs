using Scrinium.Core.Audit;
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

  /// <summary>When the event was queued (UTC); deliveries are claimed in this order.</summary>
  public DateTime CreatedAt { get; private set; }

  /// <summary>Who did what the event records (AUDIT-0): a person, a machine client or a Scrinium process's service principal.</summary>
  public Identity ActorPrincipalId { get; private set; } = default!;

  /// <summary>What <see cref="ActorPrincipalId"/> is.</summary>
  public ActorKind ActorKind { get; private set; }

  /// <summary>When it happened (UTC, from the actor's <see cref="TimeProvider"/>).</summary>
  public DateTimeOffset OccurredAt { get; private set; }

  /// <summary>The OAuth client (<c>azp</c>) it came through, or <c>null</c> (always for system work).</summary>
  public string? ClientId { get; private set; }

  /// <summary>The caller's IP address, or <c>null</c> (always for system work).</summary>
  public string? IpAddress { get; private set; }

  /// <summary>Who did what the event records, as the <see cref="Actor"/> it was written with.</summary>
  public Actor ToActor() => new(ActorPrincipalId, ActorKind, ClientId, IpAddress);

  /// <summary>One delivery per consumer subscribed to <see cref="Type"/>, saved with the event.</summary>
  public IReadOnlyList<OutboxDelivery> Deliveries => _deliveries;

  protected OutboxMessage() { }

  /// <summary>
  /// Creates an event done by <paramref name="actor"/> at <paramref name="occurredAt"/>, queued at the UTC time
  /// <paramref name="createdAt"/>, with a delivery for each consumer in <see cref="OutboxSubscriptions.Default"/>.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="type"/> has no subscription entry, or
  /// <paramref name="createdAt"/> is not UTC.</exception>
  public OutboxMessage(Identity id, string type, string payload, DateTime createdAt, Actor actor, DateTimeOffset occurredAt)
    : this(id, type, payload, createdAt, actor, occurredAt, OutboxSubscriptions.Default)
  {
  }

  /// <summary>
  /// Creates an event done by <paramref name="actor"/> at <paramref name="occurredAt"/>, queued at the UTC time
  /// <paramref name="createdAt"/>, with a delivery for each consumer in <paramref name="subscriptions"/>.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="type"/> has no subscription entry, or
  /// <paramref name="createdAt"/> is not UTC.</exception>
  public OutboxMessage(Identity id, string type, string payload, DateTime createdAt, Actor actor, DateTimeOffset occurredAt, OutboxSubscriptions subscriptions)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(type);
    ArgumentNullException.ThrowIfNull(payload);
    ArgumentNullException.ThrowIfNull(actor);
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
    ActorPrincipalId = actor.PrincipalId;
    ActorKind = actor.Kind;
    // Npgsql stores timestamptz only with offset 0.
    OccurredAt = occurredAt.ToUniversalTime();
    ClientId = actor.ClientId;
    IpAddress = actor.IpAddress;

    foreach (string consumer in subscriptions.ConsumersOf(type))
    {
      _deliveries.Add(new OutboxDelivery(id, consumer, CreatedAt));
    }
  }
}