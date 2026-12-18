namespace Scrinium.API.Endpoints;

/// <summary>The JSON body of <c>GET /api/bundles/{bundleId}/sheets</c>.</summary>
/// <param name="BundleId">The bundle (its root sheet's id).</param>
/// <param name="Name">The bundle's name.</param>
/// <param name="Sheets">The root first, then its children by sequence number.</param>
public sealed record BundleSheetsResponse(Guid BundleId, string Name, IReadOnlyList<BundleSheetResponse> Sheets);