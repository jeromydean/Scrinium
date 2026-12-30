using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Serializes search index writes per bundle across Workers. A consumer acquires the bundles of a batch
/// before it reads their state and disposes the lock after the index update returns, so the index
/// receives one bundle's writes in the order its state was read. Every index document belongs to one bundle and
/// is filed under it, so the bundle's key covers its sheets' documents too (ISSUE-21).
/// </summary>
public interface IIndexWriteLock
{
  /// <summary>
  /// Waits until no other holder has any of <paramref name="keys"/>, then holds them until the returned
  /// handle is disposed. Reads made while holding the lock see the state committed before it was taken.
  /// </summary>
  /// <param name="keys">The ids of the bundles whose documents the batch writes; may be empty.</param>
  /// <param name="ct">Cancels the wait.</param>
  /// <returns>The handle that releases the keys.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="keys"/> is null.</exception>
  Task<IAsyncDisposable> AcquireAsync(IReadOnlyCollection<Identity> keys, CancellationToken ct = default);
}