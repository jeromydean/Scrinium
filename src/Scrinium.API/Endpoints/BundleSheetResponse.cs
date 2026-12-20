namespace Scrinium.API.Endpoints;

/// <summary>One sheet of a bundle, in the JSON of <c>GET /api/bundles/{bundleId}/sheets</c>.</summary>
/// <param name="SheetId">The sheet; fetch its renditions with this id.</param>
/// <param name="PageNumber">The sheet's 1-based page number in the bundle.</param>
public sealed record BundleSheetResponse(Guid SheetId, int PageNumber);