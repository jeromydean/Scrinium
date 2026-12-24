using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Interfaces;

/// <summary>Makes an upright, black-and-white copy of a page for OCR (ING-10).</summary>
public interface IPageStraightener
{
  /// <summary>
  /// Measures how far the page's text is tilted and returns a cleaned copy with the text upright (or lying on its side
  /// or upside down, which OCR handles itself).
  /// </summary>
  /// <param name="page">The page as a one-page PDF. The caller keeps ownership; it is not disposed.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The copy, or <c>null</c> when the page has no text lines or no copy could be made (which is logged).</returns>
  Task<StraightenedPage?> StraightenAsync(Stream page, CancellationToken ct = default);
}