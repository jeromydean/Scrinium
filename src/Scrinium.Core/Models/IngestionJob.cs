using Scrinium.Core.Ingestion;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One upload being processed: its stored file goes through the stages in <see cref="IngestionStages"/>
/// until its sheets are in the bundle. A processing worker claims the job with a lease, runs a stage in a
/// short transaction and advances it; the repository changes progress, so the fields here only show it.
/// </summary>
public sealed class IngestionJob
{
  /// <summary>The maximum stored length of <see cref="UploadedBy"/>.</summary>
  public const int MaxUploadedByLength = Sheet.MaxUploadedByLength;

  /// <summary>The maximum stored length of <see cref="LockedBy"/>.</summary>
  public const int MaxLockedByLength = OutboxDelivery.MaxLockedByLength;

  /// <summary>The maximum stored length of <see cref="LastError"/>.</summary>
  public const int MaxErrorLength = OutboxDelivery.MaxErrorLength;

  /// <summary>The maximum stored length of <see cref="RejectionReason"/>.</summary>
  public const int MaxRejectionReasonLength = 500;

  private IngestionJob() { }

  /// <summary>The job id.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>The uploaded source file.</summary>
  public Identity SourceFileId { get; private set; } = default!;

  /// <summary>The bundle the sheets go into. No foreign key: the job outlives a bundle deleted meanwhile.</summary>
  public Identity BundleId { get; private set; } = default!;

  /// <summary>
  /// <c>true</c> when this upload stored the file, so this job processes it; <c>false</c> when it reused a
  /// file another upload stored, so it only attaches sheets once that file is ready.
  /// </summary>
  public bool OwnsSourceFile { get; private set; }

  /// <summary>When the upload arrived: every sheet of the upload gets this time.</summary>
  public DateTimeOffset UploadedAt { get; private set; }

  /// <summary>The uploader's subject: every sheet of the upload records it.</summary>
  public string UploadedBy { get; private set; } = string.Empty;

  /// <summary>The stage to run next, or <see cref="IngestionStage.Done"/> / <see cref="IngestionStage.Failed"/>.</summary>
  public IngestionStage Stage { get; private set; }

  /// <summary>The stage the job failed at; <c>null</c> unless <see cref="Stage"/> is <see cref="IngestionStage.Failed"/>.</summary>
  public IngestionStage? FailedStage { get; private set; }

  /// <summary>Failed attempts at the current stage.</summary>
  public int Attempts { get; private set; }

  /// <summary>The job may not be claimed before this time (UTC): a retry's backoff, or a wait for another job.</summary>
  public DateTime NotBefore { get; private set; }

  /// <summary>When the current claim's lease runs out (UTC); <c>null</c> when nobody holds it.</summary>
  public DateTime? LockedUntil { get; private set; }

  /// <summary>The processing worker holding the current claim; <c>null</c> when nobody holds it.</summary>
  public string? LockedBy { get; private set; }

  /// <summary>The error of the most recent failed attempt, for admins.</summary>
  public string? LastError { get; private set; }

  /// <summary>Why the file can't be processed, shown to the uploader; <c>null</c> unless it was rejected.</summary>
  public string? RejectionReason { get; private set; }

  /// <summary>Items of the current stage done so far, e.g. pages read by OCR; <c>null</c> when the stage reports none.</summary>
  public int? ProgressDone { get; private set; }

  /// <summary>Items the current stage has to do in all; <c>null</c> when the stage reports none.</summary>
  public int? ProgressTotal { get; private set; }

  /// <summary>When the job was created (UTC).</summary>
  public DateTime CreatedAt { get; private set; }

  /// <summary>When the job last changed (UTC).</summary>
  public DateTime UpdatedAt { get; private set; }

  /// <summary>
  /// Creates a job for an upload, due at once. It starts at <see cref="IngestionStages.First"/>.
  /// </summary>
  /// <param name="id">The job id.</param>
  /// <param name="sourceFileId">The stored file the job turns into sheets.</param>
  /// <param name="bundleId">The bundle the sheets go into.</param>
  /// <param name="ownsSourceFile">Whether this upload stored the file (otherwise it reuses an identical one).</param>
  /// <param name="contentType">The stored file's content type; decides whether the job starts by converting it.</param>
  /// <param name="uploadedAt">The upload's instant.</param>
  /// <param name="uploadedBy">The uploader.</param>
  /// <exception cref="ArgumentNullException">An id or <paramref name="contentType"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="uploadedBy"/> is blank or too long.</exception>
  public static IngestionJob Create(Identity id, Identity sourceFileId, Identity bundleId, bool ownsSourceFile, string contentType, DateTimeOffset uploadedAt, string uploadedBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(contentType);
    if (string.IsNullOrWhiteSpace(uploadedBy))
    {
      throw new ArgumentException("The uploader cannot be blank.", nameof(uploadedBy));
    }

    if (uploadedBy.Length > MaxUploadedByLength)
    {
      throw new ArgumentException($"The uploader cannot be longer than {MaxUploadedByLength} characters.", nameof(uploadedBy));
    }

    DateTime now = uploadedAt.UtcDateTime;
    return new IngestionJob
    {
      Id = id,
      SourceFileId = sourceFileId,
      BundleId = bundleId,
      OwnsSourceFile = ownsSourceFile,
      UploadedAt = uploadedAt,
      UploadedBy = uploadedBy,
      Stage = IngestionStages.First(ownsSourceFile, contentType),
      NotBefore = now,
      CreatedAt = now,
      UpdatedAt = now,
    };
  }

  /// <summary>Cuts an error message to what <see cref="LastError"/> stores.</summary>
  public static string TruncateError(string error)
  {
    ArgumentNullException.ThrowIfNull(error);
    return error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
  }

  /// <summary>Cuts a rejection reason to what <see cref="RejectionReason"/> stores.</summary>
  public static string TruncateRejectionReason(string reason)
  {
    ArgumentNullException.ThrowIfNull(reason);
    return reason.Length > MaxRejectionReasonLength ? reason[..MaxRejectionReasonLength] : reason;
  }
}