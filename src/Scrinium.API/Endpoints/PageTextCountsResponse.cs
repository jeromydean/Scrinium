namespace Scrinium.API.Endpoints;

/// <summary>How many pages of a bundle have text from each source, in the JSON of <c>GET /api/bundles/{bundleId}</c>.</summary>
/// <param name="TextLayer">Pages with text from the PDF's text layer.</param>
/// <param name="Ocr">Pages with text from OCR.</param>
/// <param name="Pending">Pages whose text was not extracted yet.</param>
public sealed record PageTextCountsResponse(int TextLayer, int Ocr, int Pending);