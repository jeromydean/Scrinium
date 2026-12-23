using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>One outbox consumer's queue (ADMIN-1).</summary>
/// <param name="Consumer">Its name, e.g. <c>search-indexer</c>.</param>
/// <param name="Pending">Deliveries still tried.</param>
/// <param name="Dead">Deliveries no longer tried.</param>
/// <param name="OldestPendingAt">When the oldest pending one's event was written (UTC), or <c>null</c>.</param>
/// <param name="ProcessedLastHour">Deliveries finished in the last hour.</param>
public sealed record OutboxConsumerResponse(string Consumer, int Pending, int Dead, DateTime? OldestPendingAt, int ProcessedLastHour)
{
  /// <summary>Maps a consumer's status.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="status"/> is null.</exception>
  public static OutboxConsumerResponse From(OutboxConsumerStatus status)
  {
    ArgumentNullException.ThrowIfNull(status);
    return new OutboxConsumerResponse(status.Consumer, status.Pending, status.Dead, status.OldestPendingAt, status.ProcessedLastHour);
  }
}