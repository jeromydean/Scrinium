namespace Scrinium.Client.Api;

/// <summary>A bundle's ACL entries, oldest first (<c>GET</c> and <c>PUT /api/bundles/{id}/access</c>).</summary>
/// <param name="Entries">The entries.</param>
public sealed record BundleAccess(IReadOnlyList<BundleAccessEntry> Entries);