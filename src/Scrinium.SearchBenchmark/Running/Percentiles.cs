namespace Scrinium.SearchBenchmark.Running;

/// <summary>Nearest-rank percentiles.</summary>
public static class Percentiles
{
  /// <summary>
  /// The <paramref name="percent"/>th percentile of <paramref name="values"/> by the nearest-rank method:
  /// the smallest value with at least that share of values at or below it. <c>null</c> for no values.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="percent"/> is outside 0..100.</exception>
  public static double? NearestRank(IEnumerable<double> values, double percent)
  {
    ArgumentNullException.ThrowIfNull(values);
    ArgumentOutOfRangeException.ThrowIfLessThan(percent, 0);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);

    double[] sorted = values.Order().ToArray();
    if (sorted.Length == 0)
    {
      return null;
    }

    int rank = (int)Math.Ceiling(percent / 100 * sorted.Length);
    return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
  }
}