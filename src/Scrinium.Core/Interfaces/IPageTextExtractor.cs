namespace Scrinium.Core.Interfaces;

/// <summary>Reads the text layer of each page of a PDF (ING-5). It never runs OCR.</summary>
public interface IPageTextExtractor
{
  /// <summary>
  /// Returns one text per page, in page order. A page without a text layer (a scan, a photo) is <c>""</c>.
  /// </summary>
  /// <param name="pdf">The PDF. The caller keeps ownership; it is not disposed.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The page texts, or <c>null</c> when the extractor can't read the file (damaged or encrypted).</returns>
  Task<IReadOnlyList<string>?> ExtractPageTextsAsync(Stream pdf, CancellationToken ct = default);
}