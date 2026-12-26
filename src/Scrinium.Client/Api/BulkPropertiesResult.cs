namespace Scrinium.Client.Api;

/// <summary>What <c>POST /api/bundles/properties</c> did to one document (WORK-1).</summary>
/// <param name="BundleId">The document.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="Previous">The values it had before, as the change that brings them back; <c>null</c> when nothing changed.</param>
/// <param name="Reason">Why it was refused, or <c>null</c>.</param>
public sealed record BulkPropertiesResult(Guid BundleId, BulkOutcome Outcome, BundlePropertiesChange? Previous, string? Reason);