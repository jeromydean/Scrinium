using Scrinium.Core.Outbox;

namespace Scrinium.Core.Interfaces;

/// <summary>Deletes outbox events every consumer has finished, once they are past retention.</summary>
public interface IOutboxRetention
{
  /// <summary>
  /// Deletes events older than the retention period whose deliveries are all processed, and counts
  /// the dead deliveries. Events with a pending or dead delivery are kept.
  /// </summary>
  Task<OutboxRetentionResult> RunAsync(CancellationToken ct);
}