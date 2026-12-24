namespace Scrinium.Client.Api;

/// <summary>One content type's count in <see cref="SearchFacets"/>.</summary>
/// <param name="ContentType">The original file's content type.</param>
/// <param name="Count">How many documents it would match.</param>
public sealed record FacetFileType(string ContentType, long Count);