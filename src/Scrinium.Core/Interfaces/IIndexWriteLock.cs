using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Serializes search index writes per entity across Workers. A consumer acquires the keys of a batch
/// before it reads their state and disposes the lock after the index update returns, so the index
/// receives one entity's writes in the order its state was read.
/// </summary>
public interface IIndexWriteLock
{
  /// <summary>
  /// Waits until no other holder has any of <paramref name="keys"/>, then holds them until the returned
  /// handle is disposed. Reads made while holding the lock see the state committed before it was taken.
  /// </summary>
  /// <param name="keys">The ids of the sheets and bundles the batch writes; may be empty.</param>
  /// <param name="ct">Cancels the wait.</param>
  /// <returns>The handle that releases the keys.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="keys"/> is null.</exception>
  Task<IAsyncDisposable> AcquireAsync(IReadOnlyCollection<Identity> keys, CancellationToken ct = default);
}