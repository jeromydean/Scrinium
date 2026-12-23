namespace Scrinium.Core.Health;

/// <summary>Percentiles of a set of values, as PostgreSQL's <c>percentile_cont</c> computes them (ADMIN-1).</summary>
public static class Percentiles
{
  /// <summary>
  /// The continuous percentile <paramref name="fraction"/> (0 to 1) of <paramref name="sorted"/>, interpolating
  /// between the two nearest values.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="sorted"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="sorted"/> is empty.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="fraction"/> is outside 0 to 1.</exception>
  public static double Continuous(IReadOnlyList<double> sorted, double fraction)
  {
    ArgumentNullException.ThrowIfNull(sorted);
    ArgumentOutOfRangeException.ThrowIfLessThan(fraction, 0);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(fraction, 1);
    if (sorted.Count == 0)
    {
      throw new ArgumentException("There are no values.", nameof(sorted));
    }

    double position = fraction * (sorted.Count - 1);
    int lower = (int)Math.Floor(position);
    int upper = (int)Math.Ceiling(position);
    return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
  }
}