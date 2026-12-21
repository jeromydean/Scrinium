namespace Scrinium.Core.Models;

/// <summary>
/// The outcome of opening a sheet's rendition: <see cref="Found"/>, <see cref="NotFound"/>,
/// <see cref="RenditionMissing"/> or <see cref="Rendering"/>. A sheet the caller may not see is
/// <see cref="NotFound"/>, so ids can't be probed.
/// </summary>
public abstract record RenditionResult
{
  private RenditionResult() { }

  /// <summary>The rendition is open; the caller must dispose its content.</summary>
  /// <param name="Blob">The opened rendition.</param>
  public sealed record Found(StoredBlob Blob) : RenditionResult;

  /// <summary>No sheet has the id, or the caller may not see its bundle.</summary>
  public sealed record NotFound : RenditionResult;

  /// <summary>
  /// The caller may see the sheet, but the rendition is not in storage and won't be rendered: the file
  /// isn't ready, the page is past its end, or rendering it failed for good.
  /// </summary>
  public sealed record RenditionMissing : RenditionResult;

  /// <summary>
  /// The rendition is not in storage yet, and a request to render it is queued (RENDER-1): ask again
  /// after <see cref="RetryAfter"/>.
  /// </summary>
  public sealed record Rendering : RenditionResult
  {
    /// <summary>How long to wait before asking again (the <c>Retry-After</c> the API sends).</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(2);
  }
}