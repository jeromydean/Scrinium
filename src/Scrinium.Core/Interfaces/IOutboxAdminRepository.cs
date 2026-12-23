using Scrinium.Core.Health;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads the outbox's queues and dead deliveries for admins, and retries dead ones (ADMIN-1).</summary>
public interface IOutboxAdminRepository
{
  /// <summary>Each consumer's queue; deliveries finished since <paramref name="processedSince"/> count as processed in the last hour.</summary>
  /// <param name="consumers">The consumers to report, even when they have no deliveries.</param>
  /// <param name="processedSince">The start of the last hour (UTC).</param>
  /// <param name="ct">Cancels the reads.</param>
  Task<IReadOnlyList<OutboxConsumerStatus>> GetConsumersAsync(IReadOnlyList<string> consumers, DateTime processedSince, CancellationToken ct = default);

  /// <summary>Every dead delivery, oldest first.</summary>
  Task<IReadOnlyList<DeadLetter>> ListDeadLettersAsync(CancellationToken ct = default);

  /// <summary>
  /// Makes the named deliveries claimable now (attempts back to 0, no lease), but only those still dead, and wakes
  /// the Worker. Runs in the caller's transaction when there is one.
  /// </summary>
  /// <returns>How many deliveries were retried.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="deliveries"/> is null.</exception>
  Task<int> RetryDeadLettersAsync(IReadOnlyCollection<DeadLetterKey> deliveries, CancellationToken ct = default);
}