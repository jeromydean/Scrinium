namespace Scrinium.Client.Api;

/// <summary>The documents like one document (SEARCH-19), as <c>GET /api/bundles/{bundleId}/similar</c> returns them.</summary>
/// <param name="BundleId">The document compared with.</param>
/// <param name="Hits">The most similar documents the user may see, best first; never the document itself. No snippets or matching pages.</param>
public sealed record SimilarDocuments(Guid BundleId, IReadOnlyList<SearchHit> Hits);