namespace Scrinium.Core.Interfaces;

/// <summary>
/// Tells the Worker that new outbox deliveries were written, so it doesn't have to wait for its next
/// poll. A signal that arrives while nobody is waiting is kept for the next wait.
/// </summary>
public interface IOutboxSignal
{
  /// <summary>Waits until new deliveries are signalled or <paramref name="timeout"/> passes.</summary>
  /// <returns><c>true</c> when a signal arrived; <c>false</c> when the timeout passed.</returns>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct);
}