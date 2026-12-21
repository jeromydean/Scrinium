using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Ingestion;

/// <summary>What the caller may see of an upload's progress.</summary>
/// <param name="JobId">The ingestion job.</param>
/// <param name="BundleId">The bundle the upload goes into.</param>
/// <param name="DocumentNumber">The bundle's number, or <c>null</c> when the bundle no longer exists.</param>
/// <param name="State">Processing, ready or failed.</param>
/// <param name="Error">For <see cref="IngestionState.Failed"/>, a short reason for the uploader; otherwise <c>null</c>.</param>
public sealed record UploadStatus(Identity JobId, Identity BundleId, long? DocumentNumber, IngestionState State, string? Error)
{
  /// <summary>Shown for a failure that was not a rejection: its details are for admins only.</summary>
  public const string GenericError = "Processing failed.";

  /// <summary>
  /// Returns the status of <paramref name="job"/> if the caller may see it, otherwise <c>null</c>. The
  /// caller needs access to the job's bundle; once that bundle is gone, only the uploader may see the job.
  /// </summary>
  /// <param name="job">The job.</param>
  /// <param name="bundle">The job's bundle with its tokens, or <c>null</c> when it no longer exists.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="callerSubject">The caller's subject, or <c>null</c>.</param>
  /// <exception cref="ArgumentNullException"><paramref name="job"/> or <paramref name="callerTokens"/> is null.</exception>
  public static UploadStatus? From(IngestionJob job, Bundle? bundle, IEnumerable<string> callerTokens, string? callerSubject)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentNullException.ThrowIfNull(callerTokens);

    bool visible = bundle is not null
      ? AccessTokens.Grants(bundle.AllowedAccessTokens, callerTokens)
      : callerSubject is not null && string.Equals(job.UploadedBy, callerSubject, StringComparison.Ordinal);
    if (!visible)
    {
      return null;
    }

    IngestionState state = StateOf(job.Stage);
    return new UploadStatus(job.Id, job.BundleId, bundle?.DocumentNumber, state, ErrorOf(state, job.RejectionReason));
  }

  /// <summary>What the uploader sees of a job at <paramref name="stage"/>.</summary>
  public static IngestionState StateOf(IngestionStage stage) => stage switch
  {
    IngestionStage.Done => IngestionState.Ready,
    IngestionStage.Failed => IngestionState.Failed,
    _ => IngestionState.Processing,
  };

  /// <summary>
  /// The error shown for <paramref name="state"/>: the rejection reason of a failed job, or
  /// <see cref="GenericError"/> when it failed for another reason (whose details are for admins only).
  /// </summary>
  public static string? ErrorOf(IngestionState state, string? rejectionReason) =>
    state == IngestionState.Failed ? rejectionReason ?? GenericError : null;
}