namespace Scrinium.Core.Models;

/// <summary>Where the text of a page came from (ING-3). Indexed as <c>text_source</c>.</summary>
public enum PageTextSource
{
  /// <summary>The PDF page's own text layer, read by the Extract stage (ING-5).</summary>
  TextLayer,

  /// <summary>Recognized from the page image by OCR in the Ocr stage (ING-3).</summary>
  Ocr,
}