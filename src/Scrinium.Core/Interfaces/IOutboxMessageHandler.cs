namespace Scrinium.Core.Interfaces;

/// <summary>
/// Handles one outbox message of one type. Used only inside the Worker's <c>SearchIndexConsumer</c>
/// until ARCH-1b replaces the per-message handlers with batch indexing; new readers of the outbox
/// implement <see cref="IOutboxConsumer"/>.
/// </summary>
public interface IOutboxMessageHandler
{
  /// <summary>The message type this handler handles.</summary>
  string MessageType { get; }

  /// <summary>Handles one message's payload; throws when it fails.</summary>
  Task HandleAsync(string payload, CancellationToken ct);
}