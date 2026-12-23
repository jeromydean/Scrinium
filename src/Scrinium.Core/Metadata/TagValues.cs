namespace Scrinium.Core.Metadata;

/// <summary>A tag's values as its events record them (POC-5).</summary>
/// <param name="Name">The name.</param>
/// <param name="Color">The colour's name.</param>
/// <param name="Description">The description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
public sealed record TagValues(string Name, string Color, string? Description, bool Archived);