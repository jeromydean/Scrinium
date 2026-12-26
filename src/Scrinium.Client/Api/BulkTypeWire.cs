namespace Scrinium.Client.Api;

/// <summary>One result of <c>POST /api/bundles/document-type</c> as sent; checked before it becomes a <see cref="BulkTypeResult"/>.</summary>
internal sealed record BulkTypeWire(Guid BundleId, string? Outcome, Guid? PreviousDocumentTypeId, string? Reason, Guid? PreviousStatusId = null);