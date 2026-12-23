using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>One original file's metadata pairs, in stored order (UI-14).</summary>
/// <param name="SourceFileId">The original's id.</param>
/// <param name="FileName">The original's file name.</param>
/// <param name="Entries">The pairs, ordered by their ordinal; a key may repeat.</param>
public sealed record BundleFileMetadata(Identity SourceFileId, string FileName, IReadOnlyList<MetadataEntry> Entries);