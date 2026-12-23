namespace Scrinium.Client.Api;

/// <summary>A page of uploads, newest first, as <c>GET /api/uploads</c> returns it (UI-20).</summary>
/// <param name="Items">The uploads.</param>
/// <param name="NextCursor">Passed as <c>after</c> for the next page; <c>null</c> on the last page.</param>
/// <param name="Counts">How many uploads each tab holds.</param>
public sealed record UploadList(IReadOnlyList<UploadEntry> Items, string? NextCursor, UploadCounts Counts);