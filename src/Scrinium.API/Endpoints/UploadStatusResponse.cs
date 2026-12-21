using Scrinium.Core.Ingestion;

namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/documents/uploads/{jobId}</c>.</summary>
/// <param name="JobId">The upload's ingestion job.</param>
/// <param name="BundleId">The bundle the upload goes into.</param>
/// <param name="DocumentNumber">The bundle's number, or <c>null</c> when the bundle no longer exists.</param>
/// <param name="State"><c>Processing</c>, <c>Ready</c> or <c>Failed</c>.</param>
/// <param name="Error">For <c>Failed</c>, a short reason; otherwise <c>null</c>.</param>
public sealed record UploadStatusResponse(Guid JobId, Guid BundleId, long? DocumentNumber, string State, string? Error)
{
  /// <summary>Maps a status to its JSON shape.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="status"/> is null.</exception>
  public static UploadStatusResponse From(UploadStatus status)
  {
    ArgumentNullException.ThrowIfNull(status);
    return new UploadStatusResponse(status.JobId.Value, status.BundleId.Value, status.DocumentNumber, status.State.ToString(), status.Error);
  }
}