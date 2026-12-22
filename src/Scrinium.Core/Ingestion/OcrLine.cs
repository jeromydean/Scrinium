namespace Scrinium.Core.Ingestion;

/// <summary>One line of words OCR read on a page, as hOCR's <c>ocr_line</c> describes it (VIEW-2).</summary>
/// <param name="Box">Where the line is on the page image.</param>
/// <param name="BaselineSlope">The baseline's slope (hOCR <c>baseline</c>, first number).</param>
/// <param name="BaselineOffset">
/// The baseline's offset in pixels from the line box's bottom edge at its left end (hOCR <c>baseline</c>, second
/// number; usually negative, as the baseline sits above the descenders).
/// </param>
/// <param name="XSize">The height of the line's letters in pixels (hOCR <c>x_size</c>), or 0 when not given.</param>
/// <param name="TextAngle">The angle the text runs at, counter-clockwise: 0, 90, 180 or 270 (hOCR <c>textangle</c>).</param>
/// <param name="Words">The line's words, in reading order.</param>
public sealed record OcrLine(OcrBox Box, double BaselineSlope, double BaselineOffset, double XSize, int TextAngle, IReadOnlyList<OcrWord> Words);