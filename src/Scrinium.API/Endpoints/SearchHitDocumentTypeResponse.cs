namespace Scrinium.API.Endpoints;

/// <summary>A search hit's document type (POC-5).</summary>
/// <param name="Id">The type's id.</param>
/// <param name="Name">Its name.</param>
public sealed record SearchHitDocumentTypeResponse(Guid Id, string Name);