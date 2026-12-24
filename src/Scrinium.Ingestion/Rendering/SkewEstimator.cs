namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Measures how far the text lines of a black-and-white page are tilted (ING-10). At the right angle, the dark pixels
/// projected across the lines fall into sharp stripes: rows of text and white gaps. Rows and columns are both scored,
/// so a page lying on its side is measured too; the quarter turn that is left is Tesseract's to find.
/// </summary>
public static class SkewEstimator
{
  /// <summary>The side of the pixel blocks averaged into one before measuring (300 DPI becomes 75).</summary>
  public const int Shrink = 4;

  /// <summary>A block is ink when its mean gray is below this.</summary>
  public const int InkBelow = 160;

  /// <summary>With fewer ink blocks than this the page counts as blank.</summary>
  public const int MinInk = 200;

  private const int MaxDegrees = 45;

  /// <summary>
  /// The tilt in degrees, counter-clockwise positive, from −45 to 45, and how sharp it is: the best angle's score over
  /// the median score (see <see cref="PageStraightener.MinSharpness"/>). A page with hardly any ink gives (0, 0).
  /// </summary>
  public static (double Degrees, double Sharpness) Measure(GrayImage page)
  {
    ArgumentNullException.ThrowIfNull(page);
    int width = page.Width / Shrink;
    int height = page.Height / Shrink;
    List<(int X, int Y)> ink = FindInk(page, width, height);
    if (ink.Count < MinInk)
    {
      return (0, 0);
    }

    int offset = (int)Math.Ceiling(Math.Sqrt(((double)width * width) + ((double)height * height))) + 1;
    double[] rows = new double[(2 * offset) + 2];
    double[] columns = new double[(2 * offset) + 2];
    double[] scores = new double[(2 * MaxDegrees) + 1];
    for (int i = 0; i < scores.Length; i++)
    {
      scores[i] = Score(ink, i - MaxDegrees, offset, rows, columns);
    }

    int coarse = Array.IndexOf(scores, scores.Max()) - MaxDegrees;
    double best = coarse;
    double bestScore = 0;
    for (int tenth = -10; tenth <= 10; tenth++)
    {
      double degrees = coarse + (tenth / 10.0);
      double score = Score(ink, degrees, offset, rows, columns);
      if (score > bestScore)
      {
        bestScore = score;
        best = degrees;
      }
    }

    Array.Sort(scores);
    return (best, bestScore / scores[scores.Length / 2]);
  }

  private static List<(int X, int Y)> FindInk(GrayImage page, int width, int height)
  {
    List<(int X, int Y)> ink = [];
    for (int y = 0; y < height; y++)
    {
      for (int x = 0; x < width; x++)
      {
        int sum = 0;
        for (int row = 0; row < Shrink; row++)
        {
          int start = (((y * Shrink) + row) * page.Width) + (x * Shrink);
          for (int column = 0; column < Shrink; column++)
          {
            sum += page.Pixels[start + column];
          }
        }

        if (sum < InkBelow * Shrink * Shrink)
        {
          ink.Add((x, y));
        }
      }
    }

    return ink;
  }

  // Each pixel's weight is split between the two nearest bins: with plain rounding, angles near 45° give false peaks.
  private static double Score(List<(int X, int Y)> ink, double degrees, int offset, double[] rows, double[] columns)
  {
    Array.Clear(rows);
    Array.Clear(columns);
    (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
    foreach ((int x, int y) in ink)
    {
      Add(rows, (x * sin) + (y * cos) + offset);
      Add(columns, (x * cos) - (y * sin) + offset);
    }

    return Math.Max(Sharpness(rows), Sharpness(columns));
  }

  private static void Add(double[] bins, double position)
  {
    int bin = (int)position;
    double part = position - bin;
    bins[bin] += 1 - part;
    bins[bin + 1] += part;
  }

  private static double Sharpness(double[] bins)
  {
    double sum = 0;
    for (int i = 1; i < bins.Length; i++)
    {
      double step = bins[i] - bins[i - 1];
      sum += step * step;
    }

    return sum;
  }
}