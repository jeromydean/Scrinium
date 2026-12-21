namespace Scrinium.API.Endpoints;

/// <summary>The JSON of a <c>202 Accepted</c> answer to <c>POST /api/documents/upload</c>.</summary>
/// <param name="JobId">The upload's ingestion job; ask <c>GET /api/documents/uploads/{jobId}</c> how it is going.</param>
/// <param name="BundleId">The bundle the upload's sheets will be added to.</param>
/// <param name="DocumentNumber">The bundle's document number.</param>
public sealed record UploadAcceptedResponse(Guid JobId, Guid BundleId, long DocumentNumber);