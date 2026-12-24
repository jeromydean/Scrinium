namespace Scrinium.Core.Ingestion;

/// <summary>
/// A copy of a page made for OCR (ING-10): cleaned to black and white and turned upright. Only OCR sees it; the page
/// PDF people view stays as uploaded, so the words read on the copy are placed back onto the tilted page
/// (<see cref="PlaceOnPage"/>).
/// </summary>
/// <param name="Pdf">The copy as a one-page PDF.</param>
/// <param name="SkewDegrees">How far the page's text is tilted, counter-clockwise; the copy was turned clockwise by this.</param>
/// <param name="ImageWidth">The copy's width in pixels. It is larger than the page, so turning cuts no corner off.</param>
/// <param name="ImageHeight">The copy's height in pixels.</param>
/// <param name="PageWidth">The width in pixels of the page image the copy was made from.</param>
/// <param name="PageHeight">The height in pixels of the page image the copy was made from.</param>
public sealed record StraightenedPage(byte[] Pdf, double SkewDegrees, int ImageWidth, int ImageHeight, int PageWidth, int PageHeight)
{
  /// <summary>
  /// Turns what OCR read on the copy into the page's words: the page image's size, the skew, and boxes in the upright
  /// frame <see cref="OcrPage.SkewDegrees"/> describes. The copy and the page share their center, so only the copy's
  /// larger margins are taken off.
  /// </summary>
  /// <param name="read">What OCR read on <see cref="Pdf"/>, in whatever resolution it rendered it.</param>
  /// <exception cref="ArgumentNullException"><paramref name="read"/> is null.</exception>
  public OcrPage PlaceOnPage(OcrPage read)
  {
    ArgumentNullException.ThrowIfNull(read);
    if (read.Width <= 0 || read.Height <= 0)
    {
      return OcrPage.Empty;
    }

    double scaleX = (double)ImageWidth / read.Width;
    double scaleY = (double)ImageHeight / read.Height;
    double marginX = (ImageWidth - PageWidth) / 2.0;
    double marginY = (ImageHeight - PageHeight) / 2.0;
    List<OcrLine> lines = new(read.Lines.Count);
    foreach (OcrLine line in read.Lines)
    {
      lines.Add(line with
      {
        Box = Place(line.Box),
        BaselineOffset = line.BaselineOffset * scaleY,
        XSize = line.XSize * scaleY,
        Words = line.Words.Select(w => w with { Box = Place(w.Box) }).ToList(),
      });
    }

    return new OcrPage(PageWidth, PageHeight, lines, SkewDegrees);

    OcrBox Place(OcrBox box) => new(
      (int)Math.Round((box.Left * scaleX) - marginX),
      (int)Math.Round((box.Top * scaleY) - marginY),
      (int)Math.Round((box.Right * scaleX) - marginX),
      (int)Math.Round((box.Bottom * scaleY) - marginY));
  }
}