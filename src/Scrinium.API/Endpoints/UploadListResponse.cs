namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/uploads</c>.</summary>
/// <param name="Items">The page's uploads, newest first.</param>
/// <param name="NextCursor">Pass as <c>after</c> for the next page; <c>null</c> after the last page.</param>
/// <param name="Counts">How many uploads each filter shows.</param>
public sealed record UploadListResponse(IReadOnlyList<UploadItemResponse> Items, string? NextCursor, UploadCountsResponse Counts);