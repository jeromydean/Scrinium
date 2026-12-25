namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// Limits how much work of one kind runs at once in the whole process. Registered as a singleton, so every job of a
/// processing worker shares the limit and more job slots don't multiply the load on a server behind it.
/// </summary>
public abstract class ConcurrencyGate : IDisposable
{
  private readonly SemaphoreSlim _slots;

  /// <summary>Creates a gate.</summary>
  /// <param name="limit">How many callers may be inside at once.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is below 1.</exception>
  protected ConcurrencyGate(int limit)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
    Limit = limit;
    _slots = new SemaphoreSlim(limit, limit);
  }

  /// <summary>How many callers may be inside at once.</summary>
  public int Limit { get; }

  /// <summary>Waits for a free slot and takes it; disposing the result gives it back.</summary>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled before a slot was free.</exception>
  public async Task<IDisposable> EnterAsync(CancellationToken ct)
  {
    await _slots.WaitAsync(ct);
    return new Slot(_slots);
  }

  /// <inheritdoc/>
  public void Dispose()
  {
    Dispose(disposing: true);
    GC.SuppressFinalize(this);
  }

  /// <summary>Releases the semaphore when <paramref name="disposing"/>.</summary>
  protected virtual void Dispose(bool disposing)
  {
    if (disposing)
    {
      _slots.Dispose();
    }
  }

  private sealed class Slot(SemaphoreSlim slots) : IDisposable
  {
    private SemaphoreSlim? _slots = slots;

    // Once only, so a slot disposed twice doesn't raise the limit.
    public void Dispose() => Interlocked.Exchange(ref _slots, null)?.Release();
  }
}