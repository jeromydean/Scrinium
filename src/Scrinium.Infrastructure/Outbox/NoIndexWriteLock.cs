using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// An <see cref="IIndexWriteLock"/> that takes no locks, for a single Worker or a database without
/// advisory locks (SQLite in tests). With several Workers use <see cref="PostgresIndexWriteLock"/>.
/// </summary>
public sealed class NoIndexWriteLock : IIndexWriteLock
{
  /// <inheritdoc />
  public Task<IAsyncDisposable> AcquireAsync(IReadOnlyCollection<Identity> keys, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(keys);
    return Task.FromResult<IAsyncDisposable>(Released.Instance);
  }

  private sealed class Released : IAsyncDisposable
  {
    public static Released Instance { get; } = new();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
  }
}