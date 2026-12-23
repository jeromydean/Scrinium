namespace Scrinium.Client.Api.Health;

/// <summary>One outbox consumer's queue (ADMIN-1).</summary>
/// <param name="Consumer">Its name, e.g. <c>search-indexer</c>.</param>
/// <param name="Pending">Deliveries still tried.</param>
/// <param name="Dead">Deliveries no longer tried.</param>
/// <param name="OldestPendingAt">When the oldest pending event was written (UTC), or <c>null</c>.</param>
/// <param name="ProcessedLastHour">Deliveries finished in the last hour.</param>
public sealed record OutboxConsumer(
  string Consumer,
  int Pending,
  int Dead,
  DateTime? OldestPendingAt,
  int ProcessedLastHour);