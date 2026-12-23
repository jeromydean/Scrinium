namespace Scrinium.API.Endpoints;

/// <summary>One original file of a bundle, in the JSON of <c>GET /api/bundles/{bundleId}</c>.</summary>
/// <param name="FileId">The original's id.</param>
/// <param name="FileName">The file name.</param>
/// <param name="ContentType">The original's media type.</param>
/// <param name="SizeBytes">The original's size in bytes.</param>
/// <param name="PageCount">The file's page count, or <c>null</c> when not known yet.</param>
public sealed record BundleFileResponse(Guid FileId, string FileName, string ContentType, long SizeBytes, int? PageCount);