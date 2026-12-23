using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Health;

/// <summary>An outbox delivery that failed too often to be tried again (ADMIN-1).</summary>
/// <param name="MessageId">The event it delivers.</param>
/// <param name="Consumer">The consumer it was for.</param>
/// <param name="MessageType">The event's type.</param>
/// <param name="EntityId">The sheet or bundle the event is about, when its payload names one.</param>
/// <param name="BundleId">The sheet's bundle, for sheet events.</param>
/// <param name="Attempts">How often it was tried.</param>
/// <param name="Error">The last attempt's error.</param>
/// <param name="CreatedAt">When the event was written (UTC).</param>
public sealed record DeadLetter(
  Identity MessageId,
  string Consumer,
  string MessageType,
  Identity? EntityId,
  Identity? BundleId,
  int Attempts,
  string? Error,
  DateTime CreatedAt);