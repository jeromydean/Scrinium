namespace Scrinium.Client.Api;

/// <summary>One document type's count in <see cref="SearchFacets"/>.</summary>
/// <param name="Id">The type's id; <c>null</c> for "No type".</param>
/// <param name="Count">How many documents it would match.</param>
public sealed record FacetDocumentType(Guid? Id, long Count);