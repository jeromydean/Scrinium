namespace Scrinium.Client.Api;

/// <summary>One status category's count in <see cref="SearchFacets"/> (WORK-1).</summary>
/// <param name="Category">One of <see cref="StatusCategories"/>.</param>
/// <param name="Count">How many documents have a status of it among the matches.</param>
public sealed record FacetStatusCategory(string Category, long Count);