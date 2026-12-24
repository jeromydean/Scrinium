namespace Scrinium.Client.Api;

/// <summary>One tag's count in <see cref="SearchFacets"/>.</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Count">How many documents it would match.</param>
public sealed record FacetTag(Guid Id, long Count);