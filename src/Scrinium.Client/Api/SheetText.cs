namespace Scrinium.Client.Api;

/// <summary>A page's text and barcodes, as <c>GET /api/sheets/{sheetId}/text</c> returns it (UI-14).</summary>
/// <param name="SheetId">The sheet.</param>
/// <param name="Text">The text (empty when the page has none), or <c>null</c> while not extracted.</param>
/// <param name="Source"><see cref="TextLayerSource"/>, <see cref="OcrSource"/> or <see cref="PendingSource"/>.</param>
public sealed record SheetText(Guid SheetId, string? Text, string Source)
{
  /// <summary>The barcodes on the page (ING-8), in order; empty when it has none.</summary>
  public IReadOnlyList<SheetBarcode> Barcodes { get; init; } = [];

  /// <summary>The text comes from the PDF's text layer.</summary>
  public const string TextLayerSource = "text_layer";

  /// <summary>The text comes from OCR.</summary>
  public const string OcrSource = "ocr";

  /// <summary>The text was not extracted yet.</summary>
  public const string PendingSource = "pending";
}