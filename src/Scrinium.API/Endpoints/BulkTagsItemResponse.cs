namespace Scrinium.API.Endpoints;

/// <summary>What <c>POST /api/bundles/tags</c> did to one document.</summary>
/// <param name="BundleId">The document.</param>
/// <param name="Outcome">One of <see cref="BulkOutcomes"/>.</param>
/// <param name="Added">The tags really added.</param>
/// <param name="Removed">The tags really removed.</param>
/// <param name="Reason">Why it was refused (<see cref="BulkOutcomes.Forbidden"/>); otherwise <c>null</c>.</param>
public sealed record BulkTagsItemResponse(Guid BundleId, string Outcome, IReadOnlyList<Guid> Added, IReadOnlyList<Guid> Removed, string? Reason);