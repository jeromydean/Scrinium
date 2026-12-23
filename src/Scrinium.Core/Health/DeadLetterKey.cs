using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Health;

/// <summary>Names one outbox delivery: an event and the consumer it is for (ADMIN-1).</summary>
/// <param name="MessageId">The event.</param>
/// <param name="Consumer">The consumer.</param>
public sealed record DeadLetterKey(Identity MessageId, string Consumer);