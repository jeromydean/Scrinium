namespace Scrinium.API.Endpoints;

/// <summary>The documents like one document (SEARCH-19), as <c>GET /api/bundles/{bundleId}/similar</c> returns them.</summary>
/// <param name="BundleId">The document compared with.</param>
/// <param name="Hits">The most similar documents the caller may see, best first; never the document itself. Hits have no snippet and no matching pages.</param>
public sealed record SimilarResponse(Guid BundleId, IReadOnlyList<SearchHitResponse> Hits);