namespace Scrinium.Core.Models;

/// <summary>
/// The outcome of opening a sheet's rendition: <see cref="Found"/>, <see cref="NotFound"/> or
/// <see cref="RenditionMissing"/>. A sheet the caller may not see is <see cref="NotFound"/>, so ids can't be probed.
/// </summary>
public abstract record RenditionResult
{
  private RenditionResult() { }

  /// <summary>The rendition is open; the caller must dispose its content.</summary>
  /// <param name="Blob">The opened rendition.</param>
  public sealed record Found(StoredBlob Blob) : RenditionResult;

  /// <summary>No sheet has the id, or the caller may not see its bundle.</summary>
  public sealed record NotFound : RenditionResult;

  /// <summary>The caller may see the sheet, but the rendition is not in storage.</summary>
  public sealed record RenditionMissing : RenditionResult;
}