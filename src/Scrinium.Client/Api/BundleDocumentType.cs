namespace Scrinium.Client.Api;

/// <summary>A document's type (POC-5).</summary>
/// <param name="Id">The type's id.</param>
/// <param name="Name">The type's name.</param>
/// <param name="Archived"><c>true</c> when the type is archived.</param>
public sealed record BundleDocumentType(Guid Id, string Name, bool Archived);