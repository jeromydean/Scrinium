using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads one page by OCR (ING-3): its words, their positions and its text (VIEW-2).</summary>
public interface IPageOcr
{
  /// <summary>Returns what OCR finds on the page; a page with no words when it finds none.</summary>
  /// <param name="page">The page as a one-page PDF (the page rendition Split stores). The caller keeps ownership; it is not disposed.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The page's words and text, or <c>null</c> when the OCR service can't read the input (damaged, not a PDF).</returns>
  Task<OcrPage?> RecognizeAsync(Stream page, CancellationToken ct = default);
}