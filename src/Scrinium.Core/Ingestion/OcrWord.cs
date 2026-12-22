namespace Scrinium.Core.Ingestion;

/// <summary>One word OCR read on a page (VIEW-2).</summary>
/// <param name="Text">The word.</param>
/// <param name="Box">Where it is on the page image.</param>
/// <param name="Confidence">Tesseract's confidence, 0 to 100.</param>
public sealed record OcrWord(string Text, OcrBox Box, int Confidence);