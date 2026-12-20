using Scrinium.Core.Models;
using Scrinium.Core.Outbox;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Reads the outbox event log under its own name: every event of a type it is subscribed to
/// (see <see cref="OutboxSubscriptions"/>) reaches it once, in batches.
/// </summary>
public interface IOutboxConsumer
{
  /// <summary>The consumer's name, as used in <see cref="OutboxSubscriptions"/> and on its deliveries.</summary>
  string Name { get; }

  /// <summary>Handles a batch of claimed messages.</summary>
  /// <returns>One outcome per message. A message without an outcome is recorded as failed.</returns>
  Task<IReadOnlyList<DeliveryOutcome>> HandleBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken ct);
}