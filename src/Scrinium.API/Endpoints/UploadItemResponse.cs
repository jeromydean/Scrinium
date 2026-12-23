using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Uploads;

using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>An upload as the Processing screen shows it (API-2).</summary>
/// <param name="JobId">The upload's ingestion job.</param>
/// <param name="BundleId">The bundle the upload goes into.</param>
/// <param name="DocumentNumber">The bundle's number, or <c>null</c> when the bundle no longer exists.</param>
/// <param name="FileName">The uploaded file's name; <c>null</c> when the caller can't read the bundle (see <paramref name="CanRead"/>).</param>
/// <param name="ContentType">The uploaded file's content type.</param>
/// <param name="SizeBytes">The uploaded file's size.</param>
/// <param name="PageCount">The pages found, once known.</param>
/// <param name="Converted">Whether the file is converted to PDF before it is split.</param>
/// <param name="UploadedAt">When the upload arrived.</param>
/// <param name="UploadedBy"><c>you</c> or <c>someone_else</c> (<see cref="PersonRelation"/>).</param>
/// <param name="State"><c>processing</c>, <c>ready</c> or <c>failed</c>.</param>
/// <param name="Stage">The chip of the stage running now or failed at; <c>null</c> when ready.</param>
/// <param name="Stages">Every stage chip, in order.</param>
/// <param name="Progress">The current stage's progress, or <c>null</c>.</param>
/// <param name="Error">For a failed upload, a short reason; otherwise <c>null</c>.</param>
/// <param name="Indexed">Whether the ready upload has reached the search index.</param>
/// <param name="CanRetry">Whether the caller may retry it now.</param>
/// <param name="CanRead">Whether the caller may read the bundle; without it the file name is hidden (it often names people).</param>
public sealed record UploadItemResponse(
  Guid JobId,
  Guid BundleId,
  long? DocumentNumber,
  string? FileName,
  string ContentType,
  long SizeBytes,
  int? PageCount,
  bool Converted,
  DateTimeOffset UploadedAt,
  string UploadedBy,
  string State,
  string? Stage,
  IReadOnlyList<UploadStageResponse> Stages,
  UploadProgressResponse? Progress,
  string? Error,
  bool Indexed,
  bool CanRetry,
  bool CanRead)
{
  /// <summary>Maps an upload to its JSON shape for the caller.</summary>
  /// <param name="entry">The upload with its file and bundle facts.</param>
  /// <param name="indexStatus">The search index's status, for <see cref="Indexed"/>.</param>
  /// <param name="callerId">The caller's principal.</param>
  /// <param name="mayRetryAll">Whether the caller may retry anyone's upload (<c>uploads.retry-all</c>).</param>
  /// <exception cref="ArgumentNullException"><paramref name="entry"/> or <paramref name="indexStatus"/> is null.</exception>
  public static UploadItemResponse From(UploadListEntry entry, IndexStatus indexStatus, Identity callerId, bool mayRetryAll = false)
  {
    ArgumentNullException.ThrowIfNull(entry);
    ArgumentNullException.ThrowIfNull(indexStatus);

    IngestionJob job = entry.Job;
    IngestionState state = UploadStatus.StateOf(job.Stage);
    bool indexed = job.Stage == IngestionStage.Done && indexStatus.IsIndexed(job.UpdatedAt);
    IngestionStage? stage = job.Stage switch
    {
      IngestionStage.Done => null,
      IngestionStage.Failed => job.FailedStage,
      _ => job.Stage,
    };
    string uploadedBy = PersonRelation.For(job.UploadedBy, callerId);
    UploadProgressResponse? progress = job is { ProgressDone: { } done, ProgressTotal: { } total } ? new UploadProgressResponse(done, total) : null;
    return new UploadItemResponse(
      job.Id.Value,
      job.BundleId.Value,
      entry.DocumentNumber,
      entry.CallerCanRead ? entry.FileName : null,
      entry.ContentType,
      entry.SizeBytes,
      entry.PageCount,
      ContentTypes.NeedsConversion(entry.ContentType),
      job.UploadedAt,
      uploadedBy,
      StateName(state),
      stage is { } s ? UploadStageChips.NameOf(s) : null,
      UploadStageChips.For(job, entry.ContentType, indexed).Select(c => new UploadStageResponse(c.Name, StageStateName(c.State))).ToList(),
      progress,
      UploadStatus.ErrorOf(state, job.RejectionReason),
      indexed,
      state == IngestionState.Failed && (uploadedBy == PersonRelation.You || mayRetryAll) && entry.DocumentNumber is not null,
      entry.CallerCanRead);
  }

  /// <summary>The JSON name of an upload's state.</summary>
  public static string StateName(IngestionState state) => state switch
  {
    IngestionState.Processing => "processing",
    IngestionState.Ready => "ready",
    IngestionState.Failed => "failed",
    _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown upload state."),
  };

  /// <summary>The JSON name of a stage chip's state.</summary>
  public static string StageStateName(UploadStageState state) => state switch
  {
    UploadStageState.Pending => "pending",
    UploadStageState.Active => "active",
    UploadStageState.Done => "done",
    UploadStageState.Failed => "failed",
    UploadStageState.Skipped => "skipped",
    _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown stage state."),
  };

  /// <summary>The JSON name of a timeline event's kind.</summary>
  public static string EventKindName(IngestionJobEventKind kind) => kind switch
  {
    IngestionJobEventKind.Received => "received",
    IngestionJobEventKind.StageFinished => "stage_finished",
    IngestionJobEventKind.RetryScheduled => "retry_scheduled",
    IngestionJobEventKind.Failed => "failed",
    IngestionJobEventKind.Restarted => "restarted",
    IngestionJobEventKind.LeaseLost => "lease_lost",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown event kind."),
  };
}