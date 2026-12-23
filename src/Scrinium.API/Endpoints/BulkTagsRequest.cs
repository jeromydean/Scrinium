namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>POST /api/bundles/tags</c> (POC-5's bulk Tag).</summary>
/// <param name="BundleIds">The documents, 1 to 100.</param>
/// <param name="Add">The tags to add to each.</param>
/// <param name="Remove">The tags to remove from each.</param>
public sealed record BulkTagsRequest(IReadOnlyList<Guid>? BundleIds, IReadOnlyList<Guid>? Add, IReadOnlyList<Guid>? Remove);