namespace Scrinium.API.Endpoints;

/// <summary>One sheet of a bundle, in the JSON of <c>GET /api/bundles/{bundleId}/sheets</c>.</summary>
/// <param name="SheetId">The sheet; fetch its renditions with this id.</param>
/// <param name="SequenceNumber">The position in the bundle: 0 for the root, 1 and up for children.</param>
public sealed record BundleSheetResponse(Guid SheetId, int SequenceNumber);