namespace Scrinium.Client.Api;

/// <summary>What <c>POST /api/documents/upload</c> answers with <c>202 Accepted</c>: the file is stored and is being processed.</summary>
/// <param name="JobId">The upload's ingestion job, for <see cref="IScriniumApiClient.GetUploadStatusAsync"/>.</param>
/// <param name="BundleId">The bundle the file's sheets go into.</param>
/// <param name="DocumentNumber">That bundle's document number (at least 1).</param>
public sealed record UploadAccepted(Guid JobId, Guid BundleId, long DocumentNumber);