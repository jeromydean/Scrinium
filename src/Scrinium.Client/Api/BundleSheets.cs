namespace Scrinium.Client.Api;

/// <summary>A bundle's sheets in viewing order, as <c>GET /api/bundles/{bundleId}/sheets</c> returns them.</summary>
/// <param name="BundleId">The bundle (its root sheet's id).</param>
/// <param name="DocumentNumber">The bundle's document number (at least 1).</param>
/// <param name="Sheets">The root first, then its children by sequence number.</param>
public sealed record BundleSheets(Guid BundleId, long DocumentNumber, IReadOnlyList<BundleSheet> Sheets);