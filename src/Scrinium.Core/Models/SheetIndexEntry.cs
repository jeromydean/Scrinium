namespace Scrinium.Core.Models;

/// <summary>Everything the search index stores about one sheet, gathered by the indexing handler.</summary>
/// <param name="Sheet">The sheet, with its page text and (for a root) its access tokens loaded.</param>
/// <param name="DocumentNumber">The bundle's document number (the root's), or <c>null</c> when unknown.</param>
/// <param name="OriginalFile">
/// The original upload the sheet's page comes from: the sheet's own source file, or the file a conversion
/// was made from. Its name, content type and size are indexed.
/// </param>
/// <param name="Metadata">The original's metadata pairs, in order.</param>
public sealed record SheetIndexEntry(Sheet Sheet, long? DocumentNumber, SourceFile OriginalFile, IReadOnlyList<MetadataEntry> Metadata);