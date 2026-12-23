namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/uploads/{jobId}</c>: the upload and its timeline.</summary>
/// <param name="Upload">The upload, as the list shows it.</param>
/// <param name="Events">Its timeline, oldest first.</param>
public sealed record UploadDetailsResponse(UploadItemResponse Upload, IReadOnlyList<UploadEventResponse> Events);