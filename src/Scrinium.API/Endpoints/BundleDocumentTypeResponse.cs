namespace Scrinium.API.Endpoints;

/// <summary>A bundle's document type in the inspector (POC-5).</summary>
/// <param name="Id">The type's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Archived"><c>true</c> when archived: shown with "(archived)", gone from pickers.</param>
public sealed record BundleDocumentTypeResponse(Guid Id, string Name, bool Archived);