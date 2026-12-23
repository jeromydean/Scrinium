namespace Scrinium.Client.Api;

/// <summary>The document type on a search hit (POC-5).</summary>
/// <param name="Id">The type's id.</param>
/// <param name="Name">The type's name.</param>
public sealed record HitDocumentType(Guid Id, string Name);