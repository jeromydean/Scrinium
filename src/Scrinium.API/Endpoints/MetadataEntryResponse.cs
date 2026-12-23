namespace Scrinium.API.Endpoints;

/// <summary>One metadata pair, in the JSON of <c>GET /api/bundles/{bundleId}/metadata</c>.</summary>
/// <param name="Key">The normalized key, e.g. <c>title</c> or <c>pdf.producer</c>.</param>
/// <param name="Value">The value as stored; dates of the well-known keys are ISO 8601 UTC.</param>
public sealed record MetadataEntryResponse(string Key, string Value);