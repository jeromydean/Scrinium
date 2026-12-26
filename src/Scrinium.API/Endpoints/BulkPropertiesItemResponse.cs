namespace Scrinium.API.Endpoints;

/// <summary>What <c>POST /api/bundles/properties</c> did to one document (WORK-1).</summary>
/// <param name="BundleId">The document.</param>
/// <param name="Outcome">One of <see cref="BulkOutcomes"/>.</param>
/// <param name="Previous">
/// The values before the change of every field that changed, by the field's name in the request, so Undo can send them back as
/// they are; empty when nothing changed.
/// </param>
/// <param name="Reason">Why it was refused (<see cref="BulkOutcomes.Forbidden"/>); otherwise <c>null</c>.</param>
public sealed record BulkPropertiesItemResponse(Guid BundleId, string Outcome, IReadOnlyDictionary<string, string?> Previous, string? Reason);