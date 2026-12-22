namespace Scrinium.Client.Viewing;

/// <summary>What the page viewer reports after drawing a page (UI-18, VIEW-2).</summary>
/// <param name="Percent">The zoom level the page is drawn at, also under a fit option.</param>
/// <param name="HasText">Whether the page has a text layer (find can mark words on it).</param>
/// <param name="IsOcr">Whether the page's text was recognized by OCR (it uses the glyphless OCR font).</param>
/// <param name="Marks">How many places find marked.</param>
public sealed record PageInfo(int Percent, bool HasText, bool IsOcr, int Marks);