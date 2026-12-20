using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;

namespace Scrinium.Worker.Handlers;

/// <summary>
/// Keeps the search index in step with the sheets. For now it hands each message of the batch to the
/// existing per-sheet handler for its type, one at a time, so search behaves exactly as before; working
/// on the whole batch at once comes in ARCH-1b.
/// </summary>
public sealed class SearchIndexConsumer : IOutboxConsumer
{
  private readonly Dictionary<string, IOutboxMessageHandler> _handlers;

  public SearchIndexConsumer(IEnumerable<IOutboxMessageHandler> handlers)
  {
    ArgumentNullException.ThrowIfNull(handlers);
    _handlers = handlers.ToDictionary(h => h.MessageType, StringComparer.Ordinal);
  }

  /// <inheritdoc />
  public string Name => OutboxSubscriptions.SearchIndexer;

  /// <inheritdoc />
  public async Task<IReadOnlyList<DeliveryOutcome>> HandleBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(messages);

    List<DeliveryOutcome> outcomes = new(messages.Count);
    foreach (OutboxMessage message in messages)
    {
      ct.ThrowIfCancellationRequested();
      if (!_handlers.TryGetValue(message.Type, out IOutboxMessageHandler? handler))
      {
        outcomes.Add(DeliveryOutcome.Failure(message.Id, $"No search index handler for message type '{message.Type}'."));
        continue;
      }

      try
      {
        await handler.HandleAsync(message.Payload, ct);
        outcomes.Add(DeliveryOutcome.Success(message.Id));
      }
      catch (Exception ex) when (ex is not OperationCanceledException)
      {
        // The dispatcher logs the failure with the message, consumer and attempt.
        outcomes.Add(DeliveryOutcome.Failure(message.Id, ex.Message));
      }
    }

    return outcomes;
  }
}