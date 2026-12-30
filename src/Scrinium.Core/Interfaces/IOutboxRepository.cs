using Scrinium.Core.Audit;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Stores outbox events and claims, completes, fails and releases their deliveries.</summary>
public interface IOutboxRepository
{
  /// <summary>Saves an event together with its deliveries.</summary>
  Task AddAsync(OutboxMessage message, CancellationToken ct = default);

  /// <summary>Saves several events and their deliveries with one save.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="messages"/> is null.</exception>
  Task AddRangeAsync(IReadOnlyCollection<OutboxMessage> messages, CancellationToken ct = default);

  /// <summary>
  /// Claims up to <paramref name="batchSize"/> of <paramref name="consumer"/>'s oldest pending deliveries
  /// that have failed fewer than <paramref name="maxAttempts"/> times, whose wait after a failure is over
  /// and that no other Worker holds a live lease on, locking them for <paramref name="lease"/>. Deliveries another Worker is claiming at
  /// the same moment are skipped, not waited for.
  /// </summary>
  /// <returns>The claimed events, oldest first.</returns>
  Task<IReadOnlyList<OutboxMessage>> ClaimAsync(string consumer, string worker, int batchSize, int maxAttempts, TimeSpan lease, CancellationToken ct = default);

  /// <summary>
  /// Marks deliveries processed and releases them, but only those <paramref name="worker"/> still holds:
  /// if the lease ran out and another Worker took a delivery, this Worker's result is dropped.
  /// </summary>
  Task CompleteAsync(string consumer, string worker, IReadOnlyCollection<Identity> messageIds, CancellationToken ct = default);

  /// <summary>
  /// Records a failed attempt and releases the delivery so any Worker can retry it after a wait that doubles
  /// with each failure (10 seconds, then 20, 40 and 80), but only if <paramref name="worker"/> still holds it.
  /// </summary>
  /// <returns>The delivery's attempt count after this failure, or <c>null</c> when the Worker no longer held it.</returns>
  Task<int?> FailAsync(string consumer, string worker, Identity messageId, string errorMessage, CancellationToken ct = default);

  /// <summary>
  /// Releases deliveries nothing was tried for (ISSUE-21), but only those <paramref name="worker"/> still holds:
  /// no attempt and no error is recorded, and any Worker can claim them at once.
  /// </summary>
  Task ReleaseAsync(string consumer, string worker, IReadOnlyCollection<Identity> messageIds, CancellationToken ct = default);
}