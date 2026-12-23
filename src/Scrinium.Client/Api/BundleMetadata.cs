namespace Scrinium.Client.Api;

/// <summary>A bundle's file metadata, as <c>GET /api/bundles/{bundleId}/metadata</c> returns it (UI-14).</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="Files">Each original file's pairs, in the order of its first page.</param>
public sealed record BundleMetadata(Guid BundleId, IReadOnlyList<FileMetadata> Files);