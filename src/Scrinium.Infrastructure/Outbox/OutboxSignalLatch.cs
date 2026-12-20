using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// The waiting half of an outbox signal: <see cref="Set"/> marks that deliveries arrived, and the
/// next <see cref="WaitAsync"/> returns at once and clears the mark. Several sets before a wait count
/// as one. Meant for one waiter (the Worker's loop); timeouts are timed by <see cref="TimeProvider"/>.
/// </summary>
public sealed class OutboxSignalLatch : IOutboxSignal
{
  private readonly Lock _gate = new();
  private readonly TimeProvider _timeProvider;
  private TaskCompletionSource _signalled = NewSource();

  public OutboxSignalLatch(TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    _timeProvider = timeProvider;
  }

  /// <summary>Marks that new deliveries arrived, waking the current or next wait.</summary>
  public void Set()
  {
    lock (_gate)
    {
      _signalled.TrySetResult();
    }
  }

  /// <inheritdoc />
  public async Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);
    ct.ThrowIfCancellationRequested();

    Task signalled;
    lock (_gate)
    {
      signalled = _signalled.Task;
    }

    if (!signalled.IsCompleted)
    {
      using (CancellationTokenSource delayCancel = CancellationTokenSource.CreateLinkedTokenSource(ct))
      {
        Task delay = Task.Delay(timeout, _timeProvider, delayCancel.Token);
        await Task.WhenAny(signalled, delay);
        await delayCancel.CancelAsync();
      }

      ct.ThrowIfCancellationRequested();
      if (!signalled.IsCompleted)
      {
        return false;
      }
    }

    lock (_gate)
    {
      if (_signalled.Task == signalled)
      {
        _signalled = NewSource();
      }
    }

    return true;
  }

  private static TaskCompletionSource NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}