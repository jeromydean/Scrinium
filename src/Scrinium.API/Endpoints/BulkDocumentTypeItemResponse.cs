namespace Scrinium.API.Endpoints;

/// <summary>What <c>POST /api/bundles/document-type</c> did to one document.</summary>
/// <param name="BundleId">The document.</param>
/// <param name="Outcome">One of <see cref="BulkOutcomes"/>.</param>
/// <param name="PreviousDocumentTypeId">The type it had before a change (<c>null</c> for none or when nothing changed), for Undo.</param>
/// <param name="PreviousStatusId">The status it had before a change (WORK-1), as for the type.</param>
/// <param name="Reason">Why it was refused (<see cref="BulkOutcomes.Forbidden"/>); otherwise <c>null</c>.</param>
public sealed record BulkDocumentTypeItemResponse(Guid BundleId, string Outcome, Guid? PreviousDocumentTypeId, Guid? PreviousStatusId, string? Reason);