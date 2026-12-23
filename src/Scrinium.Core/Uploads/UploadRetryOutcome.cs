namespace Scrinium.Core.Uploads;

/// <summary>What became of a request to retry an upload.</summary>
public enum UploadRetryOutcome
{
  /// <summary>The upload starts again.</summary>
  Restarted,

  /// <summary>The upload doesn't exist, or the caller may not see it.</summary>
  NotFound,

  /// <summary>The caller may see the upload but isn't its uploader.</summary>
  Forbidden,

  /// <summary>The upload hasn't failed (it is processing, ready, or another retry got there first).</summary>
  NotFailed,

  /// <summary>The document the upload was added to no longer exists.</summary>
  BundleGone,
}