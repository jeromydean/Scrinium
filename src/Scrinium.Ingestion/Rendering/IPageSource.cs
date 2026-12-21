namespace Scrinium.Ingestion.Rendering;

/// <summary>An opened source file the renderer reads pages from: a PDF, a JPEG or PNG image, or the frames of a TIFF.</summary>
public interface IPageSource : IDisposable
{
  /// <summary>The number of pages or frames.</summary>
  int PageCount { get; }

  /// <summary>
  /// Renders the given pages as JPEG images whose longer side is <paramref name="longerSide"/>, on a
  /// white background, the way the page is meant to be seen (rotation, orientation). Each image is made
  /// when the sequence reaches it, so only one is in memory at a time.
  /// </summary>
  /// <param name="sourceIndexes">The 0-based pages, each below <see cref="PageCount"/>.</param>
  /// <param name="longerSide">The longer side of each image, in pixels.</param>
  /// <param name="jpegQuality">The JPEG quality, 1 to 100.</param>
  IEnumerable<(int SourceIndex, byte[] Jpeg)> RenderImages(IReadOnlyList<int> sourceIndexes, int longerSide, int jpegQuality);

  /// <summary>Returns the page as a single-page PDF: a PDF page cut out, or an image frame wrapped without loss.</summary>
  /// <param name="sourceIndex">The 0-based page, below <see cref="PageCount"/>.</param>
  byte[] CreatePagePdf(int sourceIndex);
}