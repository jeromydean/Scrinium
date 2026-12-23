namespace Scrinium.Core.Uploads;

/// <summary>
/// How far the search index has caught up (UI-29, API-2): the search indexer's outbox deliveries that are
/// still pending and those that gave up (dead letters, repaired by admins in ADMIN-1).
/// </summary>
/// <param name="PendingChanges">Pending deliveries that will still be tried.</param>
/// <param name="FailedChanges">Deliveries that gave up.</param>
/// <param name="OldestPendingAt">The creation time of the oldest pending delivery (UTC), or <c>null</c> when none is pending.</param>
public sealed record IndexStatus(int PendingChanges, int FailedChanges, DateTime? OldestPendingAt)
{
  /// <summary>
  /// <c>true</c> when the live index's mapping is out of date (ADMIN-1): new changes wait until an admin
  /// rebuilds the index.
  /// </summary>
  public bool NeedsRebuild { get; init; }

  /// <summary><c>true</c> when no change waits for the index.</summary>
  public bool UpToDate => PendingChanges == 0;

  /// <summary>
  /// <c>true</c> when everything written up to <paramref name="finishedAt"/> has reached the index: no
  /// pending delivery was created at or before it. An upload's sheet events are written before its job
  /// finishes, so a finished upload is searchable once this holds for its finish time. Dead deliveries
  /// don't count: they wait for an admin, not for time.
  /// </summary>
  /// <param name="finishedAt">When the upload finished (UTC).</param>
  public bool IsIndexed(DateTime finishedAt) => OldestPendingAt is not { } oldest || oldest > finishedAt;
}