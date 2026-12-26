namespace Scrinium.API.Endpoints;

/// <summary>The body <c>POST /api/bundles/properties</c> answers (WORK-1).</summary>
/// <param name="Results">One result per document, in the order asked.</param>
/// <param name="MayNotOpen">How many of the documents now assigned the new assignee may not be able to open; 0 when none was assigned.</param>
public sealed record BulkPropertiesResponse(IReadOnlyList<BulkPropertiesItemResponse> Results, int MayNotOpen);