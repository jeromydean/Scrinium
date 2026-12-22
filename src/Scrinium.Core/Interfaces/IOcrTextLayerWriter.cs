using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Writes OCR'd words into a page PDF as invisible text, so viewers can select, copy and find them (VIEW-2).
/// </summary>
public interface IOcrTextLayerWriter
{
  /// <summary>
  /// Returns <paramref name="pagePdf"/> with <paramref name="page"/>'s words added as invisible text. A page that already
  /// carries a layer from this writer is returned unchanged, so writing twice is harmless.
  /// </summary>
  /// <param name="pagePdf">A one-page PDF (the page rendition).</param>
  /// <param name="page">What OCR read on that page.</param>
  /// <returns>The new PDF's bytes.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="pagePdf"/> is not a one-page PDF that can be read.</exception>
  byte[] Apply(byte[] pagePdf, OcrPage page);
}