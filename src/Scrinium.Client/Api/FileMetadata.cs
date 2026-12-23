namespace Scrinium.Client.Api;

/// <summary>One original file's metadata, in <see cref="BundleMetadata"/>.</summary>
/// <param name="FileId">The original's id.</param>
/// <param name="FileName">The file name.</param>
/// <param name="Entries">The pairs in stored order; a key may repeat.</param>
public sealed record FileMetadata(Guid FileId, string FileName, IReadOnlyList<MetadataPair> Entries);