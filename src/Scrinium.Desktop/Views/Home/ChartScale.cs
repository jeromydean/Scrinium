namespace Scrinium.Desktop.Views.Home;

/// <summary>The count axis of Home's chart (UI-23a): at most four lines, 0 included, at round numbers.</summary>
/// <param name="Step">The distance between two lines.</param>
/// <param name="Top">The highest line; no column is taller.</param>
public readonly record struct ChartScale(long Step, long Top)
{
  private const int Steps = 3;

  /// <summary>Returns the scale for columns up to <paramref name="highest"/>: steps of 1, 2 or 5 times a power of ten.</summary>
  public static ChartScale For(long highest)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(highest);
    for (long power = 1; ; power *= 10)
    {
      foreach (long step in (ReadOnlySpan<long>)[power, 2 * power, 5 * power])
      {
        if (highest <= Steps * step)
        {
          return new ChartScale(step, Math.Max(1, (highest + step - 1) / step) * step);
        }
      }
    }
  }

  /// <summary>The lines' values, from 0.</summary>
  public IReadOnlyList<double> Lines()
  {
    List<double> lines = [];
    for (long value = 0; value <= Top; value += Step)
    {
      lines.Add(value);
    }

    return lines;
  }
}