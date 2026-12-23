using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Stores search index rebuilds (ADMIN-1). The changes a Worker makes while it runs one are filtered by its
/// lease (<c>worker</c> must still hold it) and return <c>null</c> or <c>false</c> when it doesn't.
/// </summary>
public interface ISearchIndexRebuildRepository
{
  /// <summary>
  /// Saves a new request with its <c>SearchIndexRebuildRequested</c> event and the request's actor as
  /// <see cref="SearchIndexRebuild.RequestedBy"/>. Returns <c>null</c> when a rebuild is already active.
  /// </summary>
  Task<SearchIndexRebuild?> RequestAsync(int shards, int replicas, string refreshInterval, CancellationToken ct = default);

  /// <summary>The active rebuild, read fresh (no cache), or <c>null</c>.</summary>
  Task<SearchIndexRebuild?> GetActiveAsync(CancellationToken ct = default);

  /// <summary>One rebuild, or <c>null</c>.</summary>
  Task<SearchIndexRebuild?> GetAsync(Identity id, CancellationToken ct = default);

  /// <summary>The latest <paramref name="count"/> rebuilds, newest first.</summary>
  Task<IReadOnlyList<SearchIndexRebuild>> ListRecentAsync(int count, CancellationToken ct = default);

  /// <summary>Takes the active rebuild when no Worker holds a live lease on it, or returns <c>null</c>.</summary>
  Task<SearchIndexRebuild?> ClaimAsync(string worker, TimeSpan lease, CancellationToken ct = default);

  /// <summary>Records the target index's name before it is created, so a resumed rebuild can delete it.</summary>
  Task<bool> SetTargetAsync(Identity id, string worker, string targetIndex, CancellationToken ct = default);

  /// <summary>Moves to <see cref="SearchIndexRebuildState.Building"/> with the number of sheets to copy.</summary>
  Task<bool> StartBuildingAsync(Identity id, string worker, long total, CancellationToken ct = default);

  /// <summary>Saves the backfill's progress, extends the lease and returns the row as it is now (to see a cancel).</summary>
  Task<SearchIndexRebuild?> SaveProgressAsync(Identity id, string worker, long done, Identity lastKey, TimeSpan lease, CancellationToken ct = default);

  /// <summary>Extends the lease and returns the row as it is now.</summary>
  Task<SearchIndexRebuild?> RenewAsync(Identity id, string worker, TimeSpan lease, CancellationToken ct = default);

  /// <summary>Moves to <see cref="SearchIndexRebuildState.Finishing"/>.</summary>
  Task<bool> StartFinishingAsync(Identity id, string worker, CancellationToken ct = default);

  /// <summary>
  /// Ends it as <see cref="SearchIndexRebuildState.Done"/>, <see cref="SearchIndexRebuildState.Failed"/> or
  /// <see cref="SearchIndexRebuildState.Cancelled"/>, releases the lease and writes <c>SearchIndexRebuildFinished</c>,
  /// in one transaction.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="outcome"/> is an active state.</exception>
  Task<bool> FinishAsync(Identity id, string worker, SearchIndexRebuildState outcome, string? errorMessage, CancellationToken ct = default);

  /// <summary>
  /// Asks to cancel it and writes <c>SearchIndexRebuildCancelled</c> with the request's actor. A rebuild no Worker
  /// has started is cancelled at once.
  /// </summary>
  Task<SearchIndexCancelResult> RequestCancelAsync(Identity id, CancellationToken ct = default);
}