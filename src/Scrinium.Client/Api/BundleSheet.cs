namespace Scrinium.Client.Api;

/// <summary>One sheet of a bundle, as <c>GET /api/bundles/{bundleId}/sheets</c> returns it.</summary>
/// <param name="SheetId">The sheet; its page is fetched with this id.</param>
/// <param name="PageNumber">The sheet's 1-based page number in the bundle.</param>
public sealed record BundleSheet(Guid SheetId, int PageNumber);