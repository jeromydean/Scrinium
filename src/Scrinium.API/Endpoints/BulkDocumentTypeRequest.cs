namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>POST /api/bundles/document-type</c> (POC-5's bulk Set type).</summary>
/// <param name="BundleIds">The documents, 1 to 100.</param>
/// <param name="DocumentTypeId">The type to give each, or <c>null</c> to clear it.</param>
public sealed record BulkDocumentTypeRequest(IReadOnlyList<Guid>? BundleIds, Guid? DocumentTypeId);