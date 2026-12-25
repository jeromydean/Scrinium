using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// Holds the calls of a fake until the test releases them by key, and counts how many run at once, so tests of parallel
/// work need no real waiting. A key's release may come before its call.
/// </summary>
/// <typeparam name="TKey">What tells the calls apart, e.g. the page index.</typeparam>
public sealed class HeldCalls<TKey> where TKey : notnull
{
  // Only a test that would otherwise hang waits this long.
  private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

  private readonly ConcurrentDictionary<TKey, TaskCompletionSource> _releases = new();
  private readonly Channel<TKey> _startedSignal = Channel.CreateUnbounded<TKey>();
  private readonly Lock _gate = new();
  private readonly List<TKey> _started = [];
  private volatile bool _releaseAll;
  private int _running;
  private int _maxRunning;

  /// <summary>The keys of the calls that started, in order.</summary>
  public IReadOnlyList<TKey> Started
  {
    get
    {
      lock (_gate)
      {
        return _started.ToList();
      }
    }
  }

  /// <summary>How many calls run now.</summary>
  public int Running
  {
    get
    {
      lock (_gate)
      {
        return _running;
      }
    }
  }

  /// <summary>The most calls that ever ran at once.</summary>
  public int MaxRunning
  {
    get
    {
      lock (_gate)
      {
        return _maxRunning;
      }
    }
  }

  /// <summary>Called by the fake: returns when the test releases <paramref name="key"/>.</summary>
  public async Task EnterAsync(TKey key, CancellationToken ct)
  {
    lock (_gate)
    {
      _started.Add(key);
      _running++;
      _maxRunning = Math.Max(_maxRunning, _running);
    }

    _startedSignal.Writer.TryWrite(key);
    try
    {
      TaskCompletionSource release = ReleaseOf(key);
      if (_releaseAll)
      {
        release.TrySetResult();
      }

      await release.Task.WaitAsync(ct);
    }
    finally
    {
      lock (_gate)
      {
        _running--;
      }
    }
  }

  /// <summary>Waits until <paramref name="count"/> more calls have started.</summary>
  /// <exception cref="TimeoutException">They did not start within 30 s.</exception>
  public async Task WaitForStartedAsync(int count, CancellationToken ct)
  {
    for (int i = 0; i < count; i++)
    {
      await _startedSignal.Reader.ReadAsync(ct).AsTask().WaitAsync(Timeout, ct);
    }
  }

  /// <summary>Lets the call with this key finish.</summary>
  public void Release(TKey key) => ReleaseOf(key).TrySetResult();

  /// <summary>Makes the call with this key throw.</summary>
  public void Fail(TKey key, Exception exception) => ReleaseOf(key).TrySetException(exception);

  /// <summary>Lets every held call finish and holds no later one.</summary>
  public void ReleaseAll()
  {
    _releaseAll = true;
    foreach (TaskCompletionSource release in _releases.Values)
    {
      release.TrySetResult();
    }
  }

  private TaskCompletionSource ReleaseOf(TKey key) =>
    _releases.GetOrAdd(key, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
}