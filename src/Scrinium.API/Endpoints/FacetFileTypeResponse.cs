namespace Scrinium.API.Endpoints;

/// <summary>A file type option's count.</summary>
public sealed record FacetFileTypeResponse(string ContentType, long Count);