namespace Scrinium.API.Endpoints;

/// <summary>The JSON body of <c>GET /api/sheets/{sheetId}/text</c> (UI-14).</summary>
/// <param name="SheetId">The sheet.</param>
/// <param name="Text">The page's text (empty when the page has none), or <c>null</c> when <paramref name="Source"/> is <c>pending</c>.</param>
/// <param name="Source"><c>text_layer</c>, <c>ocr</c>, or <c>pending</c> when the text was not extracted yet (see <see cref="PageTextSources"/>).</param>
/// <param name="Barcodes">The barcodes on the page (ING-8), in order; empty when it has none.</param>
public sealed record SheetTextResponse(Guid SheetId, string? Text, string Source, IReadOnlyList<SheetBarcodeResponse> Barcodes);