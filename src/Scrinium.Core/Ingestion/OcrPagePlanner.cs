using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Decides which pages the Ocr stage reads (ING-3) and which of two texts of a page is kept. Text is
/// measured in letters and digits, so whitespace, punctuation and stray marks don't count.
/// </summary>
public static class OcrPagePlanner
{
  /// <summary>
  /// Returns the 0-based pages to read by OCR, ascending: every page without a stored text (an image page,
  /// or a PDF whose text layer couldn't be read or didn't line up with its pages), and every page whose
  /// text-layer text has fewer than <paramref name="minTextLayerChars"/> letters and digits. A page whose
  /// text came from OCR is never returned, so a resumed stage skips the pages it already read.
  /// </summary>
  /// <param name="pageCount">The file's page count.</param>
  /// <param name="stored">The page texts stored for the file. Rows past <paramref name="pageCount"/> are ignored.</param>
  /// <param name="minTextLayerChars">The fewest letters and digits a text layer needs to be kept without OCR.</param>
  /// <exception cref="ArgumentNullException"><paramref name="stored"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageCount"/> or <paramref name="minTextLayerChars"/> is negative.</exception>
  public static IReadOnlyList<int> PagesToRecognize(int pageCount, IReadOnlyList<PageText> stored, int minTextLayerChars)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(pageCount);
    ArgumentNullException.ThrowIfNull(stored);
    ArgumentOutOfRangeException.ThrowIfNegative(minTextLayerChars);

    Dictionary<int, PageText> byPage = new();
    foreach (PageText text in stored)
    {
      byPage[text.SourceIndex] = text;
    }

    List<int> pages = new();
    for (int sourceIndex = 0; sourceIndex < pageCount; sourceIndex++)
    {
      if (!byPage.TryGetValue(sourceIndex, out PageText? text)
        || (text.Source == PageTextSource.TextLayer && CountLettersAndDigits(text.Text) < minTextLayerChars))
      {
        pages.Add(sourceIndex);
      }
    }

    return pages;
  }

  /// <summary>
  /// Returns the text to store for a page that was read by OCR: the OCR text, unless the page's text layer
  /// has at least as many letters and digits (then the text layer stays). So a scan with a "Page 1" stamp in
  /// its text layer gets its OCR text, and a sparse page whose OCR is worse keeps its text layer.
  /// </summary>
  /// <param name="sourceFileId">The file the page belongs to.</param>
  /// <param name="sourceIndex">The 0-based page.</param>
  /// <param name="textLayer">The page's stored text-layer text, or <c>null</c> when it has none.</param>
  /// <param name="ocrText">What OCR read on the page (<c>""</c> when nothing).</param>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> or <paramref name="ocrText"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sourceIndex"/> is negative.</exception>
  /// <exception cref="ArgumentException"><paramref name="textLayer"/> belongs to another page or did not come from a text layer.</exception>
  public static PageText Choose(Identity sourceFileId, int sourceIndex, PageText? textLayer, string ocrText)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentNullException.ThrowIfNull(ocrText);

    if (textLayer is null)
    {
      return PageText.Create(sourceFileId, sourceIndex, ocrText, PageTextSource.Ocr);
    }

    if (textLayer.SourceFileId != sourceFileId || textLayer.SourceIndex != sourceIndex || textLayer.Source != PageTextSource.TextLayer)
    {
      throw new ArgumentException("The text layer must be a text-layer text of the same page.", nameof(textLayer));
    }

    return CountLettersAndDigits(textLayer.Text) >= CountLettersAndDigits(ocrText)
      ? textLayer
      : PageText.Create(sourceFileId, sourceIndex, ocrText, PageTextSource.Ocr);
  }

  /// <summary>Counts the letters and digits in <paramref name="text"/> (any script).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
  public static int CountLettersAndDigits(string text)
  {
    ArgumentNullException.ThrowIfNull(text);

    int count = 0;
    foreach (char c in text)
    {
      if (char.IsLetterOrDigit(c))
      {
        count++;
      }
    }

    return count;
  }
}