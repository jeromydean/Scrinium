namespace Scrinium.Core.Health;

/// <summary>One outbox consumer's queue (ADMIN-1).</summary>
/// <param name="Consumer">The consumer's name.</param>
/// <param name="Pending">Deliveries still tried.</param>
/// <param name="Dead">Deliveries no longer tried.</param>
/// <param name="OldestPendingAt">When the oldest pending delivery's event was written (UTC), or <c>null</c>.</param>
/// <param name="ProcessedLastHour">Deliveries finished in the last hour.</param>
public sealed record OutboxConsumerStatus(string Consumer, int Pending, int Dead, DateTime? OldestPendingAt, int ProcessedLastHour);