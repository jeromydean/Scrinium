namespace Scrinium.API.Endpoints;

/// <summary>A document type option's count; <paramref name="Id"/> <c>null</c> is "No type".</summary>
public sealed record FacetDocumentTypeResponse(Guid? Id, long Count);