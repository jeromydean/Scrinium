namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET</c> and <c>PUT /api/bundles/{id}/access</c>: the bundle's entries, oldest first.</summary>
/// <param name="Entries">The entries.</param>
public sealed record BundleAccessResponse(IReadOnlyList<AccessEntryResponse> Entries);