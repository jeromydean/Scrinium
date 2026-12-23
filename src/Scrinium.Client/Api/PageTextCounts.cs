namespace Scrinium.Client.Api;

/// <summary>How many pages of a bundle have text from each source, in <see cref="BundleDetails"/>.</summary>
/// <param name="TextLayer">Pages with text from the PDF's text layer.</param>
/// <param name="Ocr">Pages with text from OCR.</param>
/// <param name="Pending">Pages whose text was not extracted yet.</param>
public sealed record PageTextCounts(int TextLayer, int Ocr, int Pending);