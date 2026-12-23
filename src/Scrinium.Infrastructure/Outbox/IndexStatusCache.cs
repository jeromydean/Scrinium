using Scrinium.Core.Uploads;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Keeps the last <see cref="IndexStatus"/> for <see cref="Duration"/> (UI-29), shared by every request:
/// register it as a singleton. Concurrent requests for a stale value share one read.
/// </summary>
public sealed class IndexStatusCache : IDisposable
{
  /// <summary>How long an answer is reused.</summary>
  public static readonly TimeSpan Duration = TimeSpan.FromSeconds(5);

  private readonly TimeProvider _timeProvider;
  private readonly SemaphoreSlim _refresh = new(1, 1);
  private IndexStatus? _cached;
  private DateTimeOffset _cachedAt;

  /// <summary>Creates the cache.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is null.</exception>
  public IndexStatusCache(TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    _timeProvider = timeProvider;
  }

  /// <summary>Returns the cached status, or reads and caches a new one when it is older than <see cref="Duration"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="read"/> is null.</exception>
  public async Task<IndexStatus> GetAsync(Func<CancellationToken, Task<IndexStatus>> read, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(read);
    if (Fresh() is { } fresh)
    {
      return fresh;
    }

    await _refresh.WaitAsync(ct);
    try
    {
      if (Fresh() is { } refreshed)
      {
        return refreshed;
      }

      IndexStatus status = await read(ct);
      _cached = status;
      _cachedAt = _timeProvider.GetUtcNow();
      return status;
    }
    finally
    {
      _refresh.Release();
    }
  }

  /// <inheritdoc />
  public void Dispose() => _refresh.Dispose();

  private IndexStatus? Fresh() =>
    _cached is { } cached && _timeProvider.GetUtcNow() - _cachedAt < Duration ? cached : null;
}