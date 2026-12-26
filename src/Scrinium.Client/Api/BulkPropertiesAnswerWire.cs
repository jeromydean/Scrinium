namespace Scrinium.Client.Api;

/// <summary>The answer of <c>POST /api/bundles/properties</c> as sent.</summary>
internal sealed record BulkPropertiesAnswerWire(IReadOnlyList<BulkPropertiesWire>? Results, int MayNotOpen);