namespace Scrinium.Core.Interfaces;

/// <summary>The pre-rendered forms of one page of a source file.</summary>
/// <param name="ImageExtension">The file extension of the preview and thumbnail images, e.g. <c>.png</c>.</param>
/// <param name="OpenPreviewAsync">Opens the preview image.</param>
/// <param name="OpenThumbnailAsync">Opens the thumbnail image.</param>
/// <param name="OpenPageAsync">Opens the viewing copy: the page as a single-page PDF.</param>
/// <param name="Text">
/// The page's extracted text: <c>null</c> when not extracted, empty when the page has no text.
/// </param>
public sealed record PageRenditions(
  string ImageExtension,
  Func<CancellationToken, Task<Stream>> OpenPreviewAsync,
  Func<CancellationToken, Task<Stream>> OpenThumbnailAsync,
  Func<CancellationToken, Task<Stream>> OpenPageAsync,
  string? Text = null);