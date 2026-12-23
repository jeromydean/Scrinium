namespace Scrinium.Client.Api;

/// <summary>What <c>POST /api/bundles/document-type</c> did to one document (POC-5).</summary>
/// <param name="BundleId">The document.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="PreviousDocumentTypeId">The type it had before a change (<c>null</c> for none), for Undo.</param>
/// <param name="Reason">Why it was refused, or <c>null</c>.</param>
public sealed record BulkTypeResult(Guid BundleId, BulkOutcome Outcome, Guid? PreviousDocumentTypeId, string? Reason);