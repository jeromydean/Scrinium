namespace Scrinium.API.Endpoints;

/// <summary>The JSON body of <c>GET /api/bundles/{bundleId}/sheets</c>.</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="DocumentNumber">The bundle's document number.</param>
/// <param name="Sheets">The bundle's sheets in page order.</param>
public sealed record BundleSheetsResponse(Guid BundleId, long DocumentNumber, IReadOnlyList<BundleSheetResponse> Sheets);