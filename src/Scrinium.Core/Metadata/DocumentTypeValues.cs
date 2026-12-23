namespace Scrinium.Core.Metadata;

/// <summary>A document type's values as its events record them (POC-5).</summary>
/// <param name="Name">The name.</param>
/// <param name="Description">The description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
public sealed record DocumentTypeValues(string Name, string? Description, bool Archived);