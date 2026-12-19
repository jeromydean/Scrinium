namespace Scrinium.Core.Models;

/// <summary>One key/value pair of a file's embedded metadata, as an extractor returns it.</summary>
/// <param name="Key">The metadata key (see <c>FileMetadataKeys</c> for the well-known ones).</param>
/// <param name="Value">The value as text.</param>
public sealed record MetadataEntry(string Key, string Value);