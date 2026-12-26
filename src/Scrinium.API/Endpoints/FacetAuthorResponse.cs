namespace Scrinium.API.Endpoints;

/// <summary>An author option's count (UI-46).</summary>
/// <param name="Name">The exact name in the files' metadata, the value of the <c>authorName</c> filter.</param>
/// <param name="Count">How many documents match with this author.</param>
public sealed record FacetAuthorResponse(string Name, long Count);