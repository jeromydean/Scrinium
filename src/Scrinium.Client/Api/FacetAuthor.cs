namespace Scrinium.Client.Api;

/// <summary>One author's count in <see cref="SearchFacets"/> (UI-46).</summary>
/// <param name="Name">The exact name, as <see cref="SearchFilters.AuthorNames"/> takes it.</param>
/// <param name="Count">How many documents match with this author.</param>
public sealed record FacetAuthor(string Name, long Count);