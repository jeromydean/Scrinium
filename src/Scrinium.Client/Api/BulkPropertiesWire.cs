namespace Scrinium.Client.Api;

/// <summary>One result of <c>POST /api/bundles/properties</c> as sent; checked before it becomes a <see cref="BulkPropertiesResult"/>.</summary>
internal sealed record BulkPropertiesWire(Guid BundleId, string? Outcome, IReadOnlyDictionary<string, string?>? Previous, string? Reason);