namespace Scrinium.Client.Api;

/// <summary>How many entries of each long list <c>GET /api/search/facets</c> counts (1 to 200 each).</summary>
/// <param name="Tags">The most used tags (<c>tagLimit</c>).</param>
/// <param name="Uploaders">The most frequent uploaders (<c>uploaderLimit</c>).</param>
/// <param name="Authors">The most frequent authors (<c>authorLimit</c>, UI-46).</param>
/// <param name="Assignees">The most frequent assignees (<c>assigneeLimit</c>, WORK-1).</param>
public sealed record FacetLimits(int Tags, int Uploaders, int Authors, int Assignees = 10);