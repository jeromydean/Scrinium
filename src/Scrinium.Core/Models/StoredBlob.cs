namespace Scrinium.Core.Models;

/// <summary>A blob opened for reading. The reader owns <see cref="Content"/> and must dispose it.</summary>
/// <param name="Content">The blob's bytes, read as they arrive.</param>
/// <param name="ContentType">The content type the store keeps for the blob, or <c>null</c> when it has none.</param>
/// <param name="Length">The blob's size in bytes, or <c>null</c> when the store did not say.</param>
public sealed record StoredBlob(Stream Content, string? ContentType, long? Length);