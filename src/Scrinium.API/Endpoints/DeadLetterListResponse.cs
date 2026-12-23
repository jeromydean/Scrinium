namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/outbox/dead-letters</c> (ADMIN-1).</summary>
/// <param name="Items">The page, oldest first.</param>
/// <param name="NextCursor">Pass as <c>cursor</c> for the next page; <c>null</c> on the last one.</param>
public sealed record DeadLetterListResponse(IReadOnlyList<DeadLetterResponse> Items, string? NextCursor);