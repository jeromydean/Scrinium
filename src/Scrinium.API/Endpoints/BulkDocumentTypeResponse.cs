namespace Scrinium.API.Endpoints;

/// <summary>The body <c>POST /api/bundles/document-type</c> answers: one result per document, in the order asked.</summary>
/// <param name="Results">The results.</param>
public sealed record BulkDocumentTypeResponse(IReadOnlyList<BulkDocumentTypeItemResponse> Results);