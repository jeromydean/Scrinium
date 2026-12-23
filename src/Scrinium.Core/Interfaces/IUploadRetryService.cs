using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Retries a failed upload (API-2). Only its uploader may (admins with SEC-1).</summary>
public interface IUploadRetryService
{
  /// <summary>Starts a failed upload again from the beginning.</summary>
  /// <param name="jobId">The upload's job.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="callerSubject">The caller's subject.</param>
  /// <param name="ct">Cancels the request.</param>
  Task<UploadRetryOutcome> RetryAsync(Identity jobId, IReadOnlyList<string> callerTokens, string callerSubject, CancellationToken ct = default);
}