using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Stores requests to render missing renditions (RENDER-1). The API adds them; the processing worker
/// claims all due requests of one source file at a time, renders them and completes them.
/// </summary>
public interface IRenditionRequestRepository
{
  /// <summary>
  /// Adds a request for the rendition unless one exists (pending or failed); concurrent callers add one row.
  /// </summary>
  Task AddIfMissingAsync(Identity sourceFileId, int sourceIndex, RenditionKind kind, CancellationToken ct = default);

  /// <summary><c>true</c> when a request for the rendition failed for good (<see cref="RenditionRequest.FailedAt"/>).</summary>
  Task<bool> HasFailedAsync(Identity sourceFileId, int sourceIndex, RenditionKind kind, CancellationToken ct = default);

  /// <summary>
  /// Claims every due, unleased request of the source file whose request is due first, leasing them to
  /// <paramref name="worker"/> for <paramref name="lease"/>. Requests of that file that another worker is claiming
  /// at the same moment are left to it, so a claim never waits (ISSUE-14).
  /// </summary>
  /// <returns>The claimed requests (all of one source file), or none when nothing is due.</returns>
  Task<IReadOnlyList<RenditionRequest>> ClaimAsync(string worker, TimeSpan lease, CancellationToken ct = default);

  /// <summary>Deletes the source file's requests that <paramref name="worker"/> holds: they are rendered.</summary>
  /// <returns>How many were deleted; 0 when the lease was lost.</returns>
  Task<int> CompleteAsync(Identity sourceFileId, string worker, CancellationToken ct = default);

  /// <summary>Counts a failed attempt on the held requests and makes them due again at <paramref name="notBefore"/>.</summary>
  /// <returns>How many were updated; 0 when the lease was lost.</returns>
  Task<int> RetryLaterAsync(Identity sourceFileId, string worker, string errorMessage, DateTime notBefore, CancellationToken ct = default);

  /// <summary>Counts a failed attempt on the held requests and marks them failed for good.</summary>
  /// <returns>How many were updated; 0 when the lease was lost.</returns>
  Task<int> FailAsync(Identity sourceFileId, string worker, string errorMessage, CancellationToken ct = default);
}