using Scrinium.Core.Models;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Stores ingestion jobs and changes their progress. Every progress change names the processing worker
/// and happens only while that worker still holds the job's lease: if the lease ran out and another
/// worker took the job, the change is dropped and the call returns <c>false</c>.
/// </summary>
public interface IIngestionJobRepository
{
  /// <summary>Adds a job and its <see cref="IngestionJobEventKind.Received"/> event. Saves immediately.</summary>
  Task AddAsync(IngestionJob job, CancellationToken ct = default);

  /// <summary>Returns a job, not tracked for changes, or <c>null</c>.</summary>
  Task<IngestionJob?> GetByIdAsync(Identity id, CancellationToken ct = default);

  /// <summary>
  /// Claims the unfinished job that has been due longest and that no worker holds a live lease on, and
  /// locks it for <paramref name="lease"/>. A job another worker is claiming at the same moment is
  /// skipped, not waited for.
  /// </summary>
  /// <returns>The claimed job, or <c>null</c> when none is due.</returns>
  Task<IngestionJob?> ClaimAsync(string worker, TimeSpan lease, CancellationToken ct = default);

  /// <summary>
  /// Moves a job past <paramref name="finishedStage"/> (to <see cref="Ingestion.IngestionStages.Next"/>), resets its
  /// attempt count and progress, records a <see cref="IngestionJobEventKind.StageFinished"/> event with
  /// <paramref name="detail"/> and renews its lease for <paramref name="lease"/>; moving to
  /// <see cref="IngestionStage.Done"/> releases it instead.
  /// </summary>
  Task<bool> AdvanceAsync(Identity jobId, string worker, IngestionStage finishedStage, string? detail, TimeSpan lease, CancellationToken ct = default);

  /// <summary>Renews a job's lease for <paramref name="lease"/>, staying at its stage (a long stage that commits in batches).</summary>
  Task<bool> RenewLeaseAsync(Identity jobId, string worker, TimeSpan lease, CancellationToken ct = default);

  /// <summary>Records how far the current stage has got, e.g. pages read by OCR. Records no event.</summary>
  Task<bool> ReportProgressAsync(Identity jobId, string worker, int done, int total, CancellationToken ct = default);

  /// <summary>Releases a job until <paramref name="notBefore"/> without counting an attempt (it waits for another job).</summary>
  Task<bool> DeferAsync(Identity jobId, string worker, DateTime notBefore, CancellationToken ct = default);

  /// <summary>
  /// Records a failed attempt at the current stage (and a <see cref="IngestionJobEventKind.RetryScheduled"/>
  /// event) and releases the job until <paramref name="notBefore"/>.
  /// </summary>
  Task<bool> RetryLaterAsync(Identity jobId, string worker, string errorMessage, DateTime notBefore, CancellationToken ct = default);

  /// <summary>
  /// Fails a job for good, remembers the stage it failed at, records a <see cref="IngestionJobEventKind.Failed"/>
  /// event and releases it. <paramref name="rejectionReason"/> is shown to the uploader; <c>null</c> shows a
  /// generic message.
  /// </summary>
  Task<bool> FailAsync(Identity jobId, string worker, string errorMessage, string? rejectionReason, CancellationToken ct = default);

  /// <summary><c>true</c> when an unfinished job other than <paramref name="exceptJobId"/> adds sheets to the bundle.</summary>
  Task<bool> HasUnfinishedForBundleAsync(Identity bundleId, Identity? exceptJobId = null, CancellationToken ct = default);

  /// <summary><c>true</c> when an unfinished job other than <paramref name="exceptJobId"/> uses the source file.</summary>
  Task<bool> HasUnfinishedForSourceFileAsync(Identity sourceFileId, Identity? exceptJobId = null, CancellationToken ct = default);

  /// <summary>
  /// Starts a failed job again at <paramref name="stage"/> (API-2): resets its attempts, errors, progress and
  /// claim, makes it due at once and records a <see cref="IngestionJobEventKind.Restarted"/> event.
  /// </summary>
  /// <returns><c>false</c> when the job doesn't exist or isn't failed (another retry got there first).</returns>
  Task<bool> RestartAsync(Identity jobId, bool ownsSourceFile, IngestionStage stage, CancellationToken ct = default);

  /// <summary>Returns a job's timeline, oldest first.</summary>
  Task<IReadOnlyList<IngestionJobEvent>> GetEventsAsync(Identity jobId, CancellationToken ct = default);

  /// <summary>Returns a page of the uploads the caller may see, newest first.</summary>
  Task<UploadListPage> ListAsync(UploadListQuery query, CancellationToken ct = default);

  /// <summary>Returns one upload with its file and bundle facts if the caller may see it, otherwise <c>null</c>.</summary>
  Task<UploadListEntry?> FindVisibleAsync(Identity jobId, IReadOnlyList<string> callerTokens, string? callerSubject, CancellationToken ct = default);

  /// <summary>Counts the uploads the caller may see under each filter.</summary>
  Task<UploadCounts> CountAsync(IReadOnlyList<string> callerTokens, string? callerSubject, CancellationToken ct = default);
}