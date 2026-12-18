namespace Scrinium.Client.Api;

/// <summary>One sheet of a bundle, as <c>GET /api/bundles/{bundleId}/sheets</c> returns it.</summary>
/// <param name="SheetId">The sheet; its page is fetched with this id.</param>
/// <param name="SequenceNumber">The position in the bundle: 0 for the root, 1 and up for children.</param>
public sealed record BundleSheet(Guid SheetId, int SequenceNumber);