namespace Scrinium.API.Endpoints;

/// <summary>A status category's count (WORK-1): how many documents have any of its statuses.</summary>
public sealed record FacetStatusCategoryResponse(string Category, long Count);