using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Retries a failed upload (API-2). Its uploader may, and anyone with <c>uploads.retry-all</c>.</summary>
public interface IUploadRetryService
{
  /// <summary>Starts a failed upload again from the beginning.</summary>
  /// <param name="jobId">The upload's job.</param>
  /// <param name="viewer">The caller, and which uploads they may see.</param>
  /// <param name="mayRetryAll"><c>true</c> when the caller may retry anyone's upload (<c>uploads.retry-all</c>).</param>
  /// <param name="ct">Cancels the request.</param>
  Task<UploadRetryOutcome> RetryAsync(Identity jobId, UploadViewer viewer, bool mayRetryAll, CancellationToken ct = default);
}