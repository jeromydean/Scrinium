namespace Scrinium.API.Endpoints;

/// <summary>The JSON body of <c>GET /api/bundles/{bundleId}/metadata</c> (UI-14).</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="Files">Each original file's metadata, in the order of its first page.</param>
public sealed record BundleMetadataResponse(Guid BundleId, IReadOnlyList<FileMetadataResponse> Files);