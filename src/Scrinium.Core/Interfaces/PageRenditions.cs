using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// The rendered forms of one page of a source file. A kind that was not rendered (not asked for in the
/// <see cref="RenderRequest"/>) is <c>null</c>, and nothing is stored for it.
/// </summary>
/// <param name="SourceIndex">The 0-based page or frame.</param>
/// <param name="ImageExtension">The file extension of the thumbnail and preview images, e.g. <c>.jpg</c>.</param>
/// <param name="OpenThumbnailAsync">Opens the thumbnail image, or <c>null</c> when it was not rendered.</param>
/// <param name="OpenPageAsync">Opens the viewing copy (the page as a single-page PDF), or <c>null</c> when it was not rendered.</param>
/// <param name="OpenPreviewAsync">Opens the preview image, or <c>null</c> when it was not rendered (always at upload, D18).</param>
/// <param name="Text">
/// The page's extracted text: <c>null</c> when not extracted, empty when the page has no text.
/// </param>
public sealed record PageRenditions(
  int SourceIndex,
  string ImageExtension,
  Func<CancellationToken, Task<Stream>>? OpenThumbnailAsync,
  Func<CancellationToken, Task<Stream>>? OpenPageAsync,
  Func<CancellationToken, Task<Stream>>? OpenPreviewAsync = null,
  string? Text = null)
{
  /// <summary>Returns the opener of <paramref name="kind"/>, or <c>null</c> when that kind was not rendered.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is unknown.</exception>
  public Func<CancellationToken, Task<Stream>>? OpenerFor(RenditionKind kind) => kind switch
  {
    RenditionKind.Thumbnail => OpenThumbnailAsync,
    RenditionKind.Page => OpenPageAsync,
    RenditionKind.Preview => OpenPreviewAsync,
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown rendition kind."),
  };

  /// <summary>The content type of <paramref name="kind"/>: PDF for the page, the image type for the others.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is unknown.</exception>
  public string ContentTypeOf(RenditionKind kind) => kind switch
  {
    RenditionKind.Page => ContentTypes.Pdf,
    RenditionKind.Thumbnail or RenditionKind.Preview => ContentTypes.FromExtension(ImageExtension),
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown rendition kind."),
  };
}