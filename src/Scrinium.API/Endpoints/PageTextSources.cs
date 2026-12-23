using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>The names of a page text's source in the JSON of <c>GET /api/sheets/{sheetId}/text</c>.</summary>
public static class PageTextSources
{
  /// <summary>From the PDF's text layer.</summary>
  public const string TextLayer = "text_layer";

  /// <summary>From OCR.</summary>
  public const string Ocr = "ocr";

  /// <summary>Not extracted yet.</summary>
  public const string Pending = "pending";

  /// <summary>Returns the name of <paramref name="source"/>; <see cref="Pending"/> for <c>null</c>.</summary>
  public static string For(PageTextSource? source) => source switch
  {
    PageTextSource.TextLayer => TextLayer,
    PageTextSource.Ocr => Ocr,
    _ => Pending,
  };
}