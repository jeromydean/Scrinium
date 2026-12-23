using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Processes one batch for each outbox consumer: claims its deliveries with a lease, hands them to the
/// consumer, and records each outcome. Create one per scope (it depends on scoped repositories and
/// consumers); the worker creates a scope per batch.
/// </summary>
public sealed partial class OutboxDispatcher
{
  /// <summary>Deliveries that fail this many times are dead: no longer claimed.</summary>
  public const int MaxAttempts = 5;

  private const string MissingOutcomeError = "The consumer returned no outcome for this message.";

  private readonly IOutboxRepository _outboxRepository;
  private readonly IReadOnlyList<IOutboxConsumer> _consumers;
  private readonly IReadOnlyList<IOutboxConsumerGate> _gates;
  private readonly OutboxOptions _options;
  private readonly OutboxWorkerId _workerId;
  private readonly ILogger<OutboxDispatcher> _logger;

  public OutboxDispatcher(
    IOutboxRepository outboxRepository,
    IEnumerable<IOutboxConsumer> consumers,
    IEnumerable<IOutboxConsumerGate> gates,
    IOptions<OutboxOptions> options,
    OutboxWorkerId workerId,
    ILogger<OutboxDispatcher> logger)
  {
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(consumers);
    ArgumentNullException.ThrowIfNull(gates);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(workerId);
    ArgumentNullException.ThrowIfNull(logger);

    _outboxRepository = outboxRepository;
    _consumers = consumers.ToList();
    _gates = gates.ToList();
    _options = options.Value;
    _workerId = workerId;
    _logger = logger;
  }

  /// <summary>Claims and processes up to one batch for each consumer whose gates (<see cref="IOutboxConsumerGate"/>) are all open.</summary>
  /// <returns><c>true</c> when any consumer's claim filled the batch, so more work is likely waiting.</returns>
  public async Task<bool> DispatchBatchAsync(CancellationToken ct)
  {
    bool anyFull = false;
    foreach (IOutboxConsumer consumer in _consumers)
    {
      ct.ThrowIfCancellationRequested();
      if (!await IsOpenAsync(consumer.Name, ct))
      {
        continue;
      }

      IReadOnlyList<OutboxMessage> messages = await _outboxRepository.ClaimAsync(
        consumer.Name, _workerId.Value, _options.BatchSize, MaxAttempts, _options.LeaseDuration, ct);
      if (messages.Count == 0)
      {
        continue;
      }

      anyFull |= messages.Count >= _options.BatchSize;
      LogClaimed(_logger, messages.Count, consumer.Name, _workerId.Value);

      IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(consumer, messages, ct);
      await RecordOutcomesAsync(consumer.Name, messages, outcomes, ct);
    }

    return anyFull;
  }

  private async Task<bool> IsOpenAsync(string consumer, CancellationToken ct)
  {
    foreach (IOutboxConsumerGate gate in _gates)
    {
      if (string.Equals(gate.Consumer, consumer, StringComparison.Ordinal) && !await gate.IsOpenAsync(ct))
      {
        return false;
      }
    }

    return true;
  }

  private async Task<IReadOnlyList<DeliveryOutcome>> HandleAsync(IOutboxConsumer consumer, IReadOnlyList<OutboxMessage> messages, CancellationToken ct)
  {
    try
    {
      return await consumer.HandleBatchAsync(messages, ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      LogConsumerFailed(_logger, ex, consumer.Name, messages.Count);
      return messages.Select(m => DeliveryOutcome.Failure(m.Id, ex.Message)).ToList();
    }
  }

  private async Task RecordOutcomesAsync(string consumer, IReadOnlyList<OutboxMessage> messages, IReadOnlyList<DeliveryOutcome> outcomes, CancellationToken ct)
  {
    Dictionary<Identity, DeliveryOutcome> byMessage = new();
    foreach (DeliveryOutcome outcome in outcomes)
    {
      byMessage[outcome.MessageId] = outcome;
    }

    List<Identity> succeeded = new();
    foreach (OutboxMessage message in messages)
    {
      DeliveryOutcome outcome = byMessage.GetValueOrDefault(message.Id) ?? DeliveryOutcome.Failure(message.Id, MissingOutcomeError);
      if (outcome.Succeeded)
      {
        succeeded.Add(message.Id);
        continue;
      }

      string error = outcome.Error ?? MissingOutcomeError;
      int? attempts = await _outboxRepository.FailAsync(consumer, _workerId.Value, message.Id, error, ct);
      if (attempts is null)
      {
        LogLeaseLost(_logger, message.Type, message.Id.Value, consumer);
      }
      else if (attempts >= MaxAttempts)
      {
        LogDeadLetter(_logger, message.Type, message.Id.Value, consumer, attempts.Value, error);
      }
      else
      {
        LogDeliveryFailed(_logger, message.Type, message.Id.Value, consumer, attempts.Value, error);
      }
    }

    await _outboxRepository.CompleteAsync(consumer, _workerId.Value, succeeded, ct);
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Claimed {Count} outbox deliveries for {Consumer} as {Worker}")]
  private static partial void LogClaimed(ILogger logger, int count, string consumer, string worker);

  [LoggerMessage(Level = LogLevel.Error, Message = "Outbox consumer {Consumer} failed on a batch of {Count}; every message in it is recorded as failed")]
  private static partial void LogConsumerFailed(ILogger logger, Exception exception, string consumer, int count);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox message {Type} ({Id}) failed for {Consumer} on attempt {Attempt}: {Error}")]
  private static partial void LogDeliveryFailed(ILogger logger, string type, Guid id, string consumer, int attempt, string error);

  [LoggerMessage(Level = LogLevel.Error, Message = "Outbox message {Type} ({Id}) is dead for {Consumer} after {Attempt} attempts and won't be retried: {Error}")]
  private static partial void LogDeadLetter(ILogger logger, string type, Guid id, string consumer, int attempt, string error);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox message {Type} ({Id}) failed for {Consumer}, but this Worker's lease had run out; the result is dropped")]
  private static partial void LogLeaseLost(ILogger logger, string type, Guid id, string consumer);
}