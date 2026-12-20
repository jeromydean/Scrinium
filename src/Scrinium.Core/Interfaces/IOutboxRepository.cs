using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Stores and retrieves transactional outbox messages.</summary>
public interface IOutboxRepository
{
  Task AddAsync(OutboxMessage message, CancellationToken ct = default);

  /// <summary>
  /// Queues a <c>SheetIndexed</c> message for every sheet, saving <paramref name="batchSize"/> messages
  /// per transaction. Used by the search index rebuild.
  /// </summary>
  /// <returns>The number of messages queued (one per sheet).</returns>
  Task<int> AddSheetIndexMessagesForAllSheetsAsync(int batchSize, CancellationToken ct = default);

  /// <summary>
  /// Returns the oldest unprocessed messages of the given types that have failed fewer
  /// than <paramref name="maxAttempts"/> times. Filtering by type and attempts keeps
  /// unknown or poison messages from blocking the queue.
  /// </summary>
  Task<IReadOnlyList<OutboxMessage>> GetUnprocessedAsync(int batchSize, IReadOnlyCollection<string> messageTypes, int maxAttempts, CancellationToken ct = default);

  Task MarkAsProcessedAsync(Identity id, CancellationToken ct = default);

  /// <summary>Records a failed processing attempt for a message.</summary>
  Task RecordFailureAsync(Identity id, string errorMessage, CancellationToken ct = default);
}