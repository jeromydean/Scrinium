namespace Scrinium.API.Endpoints;

/// <summary>One original file's metadata, in the JSON of <c>GET /api/bundles/{bundleId}/metadata</c>.</summary>
/// <param name="FileId">The original's id.</param>
/// <param name="FileName">The file name.</param>
/// <param name="Entries">The pairs in stored order; a key may repeat.</param>
public sealed record FileMetadataResponse(Guid FileId, string FileName, IReadOnlyList<MetadataEntryResponse> Entries);