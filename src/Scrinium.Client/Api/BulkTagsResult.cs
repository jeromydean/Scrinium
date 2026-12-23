namespace Scrinium.Client.Api;

/// <summary>What <c>POST /api/bundles/tags</c> did to one document (POC-5).</summary>
/// <param name="BundleId">The document.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="Added">The tags really added.</param>
/// <param name="Removed">The tags really removed.</param>
/// <param name="Reason">Why it was refused, or <c>null</c>.</param>
public sealed record BulkTagsResult(Guid BundleId, BulkOutcome Outcome, IReadOnlyList<Guid> Added, IReadOnlyList<Guid> Removed, string? Reason);