namespace Scrinium.Core.Models;

/// <summary>How many pages of a bundle have text from each source (UI-14).</summary>
/// <param name="TextLayer">Pages whose text comes from the PDF's text layer.</param>
/// <param name="Ocr">Pages whose text comes from OCR.</param>
/// <param name="Pending">Pages whose text was not extracted yet.</param>
public sealed record PageTextCounts(int TextLayer, int Ocr, int Pending)
{
  /// <summary>Counts the sources of a bundle's sheets.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sheets"/> is null.</exception>
  public static PageTextCounts From(IEnumerable<SheetTextSource> sheets)
  {
    ArgumentNullException.ThrowIfNull(sheets);

    int textLayer = 0;
    int ocr = 0;
    int pending = 0;
    foreach (SheetTextSource sheet in sheets)
    {
      switch (sheet.Source)
      {
        case PageTextSource.TextLayer:
          textLayer++;
          break;
        case PageTextSource.Ocr:
          ocr++;
          break;
        default:
          pending++;
          break;
      }
    }

    return new PageTextCounts(textLayer, ocr, pending);
  }
}