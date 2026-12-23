using Scrinium.Core.Health;

namespace Scrinium.Infrastructure.Health;

/// <summary>
/// Keeps the API's last dependency check results for <see cref="Duration"/> (ADMIN-1), shared by the health page
/// requests: register it as a singleton. Concurrent requests for a stale value share one run.
/// </summary>
public sealed class DependencyCheckCache : IDisposable
{
  /// <summary>How long results are reused.</summary>
  public static readonly TimeSpan Duration = TimeSpan.FromSeconds(10);

  private readonly TimeProvider _timeProvider;
  private readonly SemaphoreSlim _refresh = new(1, 1);
  private IReadOnlyList<CheckedDependency>? _cached;
  private DateTimeOffset _cachedAt;

  /// <summary>Creates the cache.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is null.</exception>
  public DependencyCheckCache(TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    _timeProvider = timeProvider;
  }

  /// <summary>Returns the cached results, or runs <paramref name="run"/> and caches its results when they are older than <see cref="Duration"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="run"/> is null.</exception>
  public async Task<IReadOnlyList<CheckedDependency>> GetAsync(Func<CancellationToken, Task<IReadOnlyList<CheckedDependency>>> run, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(run);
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

      IReadOnlyList<CheckedDependency> results = await run(ct);
      _cached = results;
      _cachedAt = _timeProvider.GetUtcNow();
      return results;
    }
    finally
    {
      _refresh.Release();
    }
  }

  /// <inheritdoc />
  public void Dispose() => _refresh.Dispose();

  private IReadOnlyList<CheckedDependency>? Fresh() =>
    _cached is { } cached && _timeProvider.GetUtcNow() - _cachedAt < Duration ? cached : null;
}