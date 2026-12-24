namespace Scrinium.Core.Ingestion;

/// <summary>
/// Judges what OCR read on a page (ING-10): whether it is so poor that a straightened copy is worth a second read, and
/// which of the two reads is kept. The limits were measured in <c>docs/benchmarks/ING-10.md</c>.
/// </summary>
public static class OcrReadQuality
{
  /// <summary>Words from this confidence up count as read.</summary>
  public const int MinWordConfidence = 60;

  /// <summary>With fewer letters and digits than this in words that count as read, a page is read again.</summary>
  public const int MinLetters = 100;

  /// <summary>With a lower mean word confidence than this, a page is read again (good pages have 87 and more).</summary>
  public const int MinMeanConfidence = 80;

  /// <summary>With lines tilted this many degrees or more, a page is read again: Tesseract starts to lose words at about 3.</summary>
  public const double MinTiltDegrees = 2;

  /// <summary>The straightened read is kept when it has at least this share of the first read's letters.</summary>
  public const double MinLetterShare = 0.8;

  /// <summary>Whether the page is worth reading again from a straightened copy.</summary>
  /// <param name="read">What OCR read, or <c>null</c> when it couldn't read the page.</param>
  public static bool NeedsStraightening(OcrPage? read)
  {
    if (read is null || CountLetters(read) < MinLetters)
    {
      return true;
    }

    return read.Lines.SelectMany(l => l.Words).Average(w => w.Confidence) < MinMeanConfidence
      || MedianTilt(read) >= MinTiltDegrees;
  }

  /// <summary>
  /// Whether the read of the straightened copy replaces the first one. Counting must not decide alone: on a tilted page
  /// Tesseract breaks words into pieces, which gives more words but not more text. So the straightened read wins unless
  /// it clearly has less, which means the angle was wrong.
  /// </summary>
  /// <param name="first">What OCR read on the page itself, or <c>null</c> when it couldn't read it.</param>
  /// <param name="straightened">What OCR read on the straightened copy.</param>
  /// <exception cref="ArgumentNullException"><paramref name="straightened"/> is null.</exception>
  public static bool PrefersStraightened(OcrPage? first, OcrPage straightened)
  {
    ArgumentNullException.ThrowIfNull(straightened);
    int letters = CountLetters(straightened);
    return letters > 0 && letters >= MinLetterShare * (first is null ? 0 : CountLetters(first));
  }

  private static int CountLetters(OcrPage page) =>
    page.Lines.SelectMany(l => l.Words).Where(w => w.Confidence >= MinWordConfidence).Sum(w => w.Text.Count(char.IsLetterOrDigit));

  // The tilt of the line the middle word is on, so a few stray lines don't decide.
  private static double MedianTilt(OcrPage page)
  {
    List<double> tilts = page.Lines.SelectMany(l => l.Words.Select(_ => Tilt(l))).Order().ToList();
    return tilts[tilts.Count / 2];
  }

  // Tesseract gives no slope for lines that run up or down the page, so a page lying on its side counts as tilted.
  private static double Tilt(OcrLine line) =>
    line.TextAngle is 90 or 270 ? MinTiltDegrees : Math.Atan(Math.Abs(line.BaselineSlope)) * 180 / Math.PI;
}