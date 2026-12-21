namespace Scrinium.Core.Interfaces;

/// <summary>Reads the text of one page by OCR (ING-3).</summary>
public interface IPageOcr
{
  /// <summary>Returns the text OCR finds on the page, whitespace tidied; <c>""</c> when it finds none.</summary>
  /// <param name="page">The page as a one-page PDF (the page rendition Split stores). The caller keeps ownership; it is not disposed.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The page's text, or <c>null</c> when the OCR service can't read the input (damaged, not a PDF).</returns>
  Task<string?> RecognizeAsync(Stream page, CancellationToken ct = default);
}