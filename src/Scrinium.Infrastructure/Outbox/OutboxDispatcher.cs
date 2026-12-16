using Microsoft.Extensions.Logging;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Processes one batch of outbox messages. Create one per scope (it depends on scoped
/// repositories and handlers); the worker creates a scope per batch.
/// </summary>
public sealed partial class OutboxDispatcher
{
  /// <summary>Messages that fail this many times are no longer retried.</summary>
  public const int MaxAttempts = 5;

  private readonly IOutboxRepository _outboxRepository;
  private readonly IReadOnlyDictionary<string, IOutboxMessageHandler> _handlers;
  private readonly ILogger<OutboxDispatcher> _logger;

  public OutboxDispatcher(
    IOutboxRepository outboxRepository,
    IEnumerable<IOutboxMessageHandler> handlers,
    ILogger<OutboxDispatcher> logger)
  {
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(handlers);
    ArgumentNullException.ThrowIfNull(logger);

    _outboxRepository = outboxRepository;
    _handlers = handlers.ToDictionary(h => h.MessageType, StringComparer.Ordinal);
    _logger = logger;
  }

  /// <summary>Processes up to <paramref name="batchSize"/> messages.</summary>
  /// <returns>The number of messages processed successfully.</returns>
  public async Task<int> DispatchBatchAsync(int batchSize, CancellationToken ct)
  {
    IReadOnlyList<OutboxMessage> messages = await _outboxRepository.GetUnprocessedAsync(
      batchSize, _handlers.Keys.ToList(), MaxAttempts, ct);

    int processed = 0;
    foreach (OutboxMessage message in messages)
    {
      ct.ThrowIfCancellationRequested();
      IOutboxMessageHandler handler = _handlers[message.Type];
      LogProcessing(_logger, message.Type, message.Id.Value);

      try
      {
        await handler.HandleAsync(message.Payload, ct);
      }
      catch (Exception ex) when (ex is not OperationCanceledException)
      {
        LogHandlerFailed(_logger, ex, message.Type, message.Id.Value, message.Attempts + 1);
        await _outboxRepository.RecordFailureAsync(message.Id, ex.Message, ct);
        continue;
      }

      await _outboxRepository.MarkAsProcessedAsync(message.Id, ct);
      processed++;
    }

    return processed;
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Processing outbox message {Type} ({Id})")]
  private static partial void LogProcessing(ILogger logger, string type, Guid id);

  [LoggerMessage(Level = LogLevel.Error, Message = "Outbox message {Type} ({Id}) failed on attempt {Attempt}")]
  private static partial void LogHandlerFailed(ILogger logger, Exception exception, string type, Guid id, int attempt);
}