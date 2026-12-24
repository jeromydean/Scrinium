namespace Scrinium.DocumentGenerator.Load;

/// <summary>When the simulated users search (ADMIN-4): the rate over time and how many searches are due by a moment.</summary>
public sealed class SearchLoadPlan
{
  /// <summary>How long one rise and fall of <see cref="SearchLoadPattern.Wave"/> takes.</summary>
  public static readonly TimeSpan WavePeriod = TimeSpan.FromMinutes(5);

  // How far the wave goes above and below the rate, as a share of it.
  private const double WaveHeight = 0.8;

  // Keeps rounding errors from holding back a search that is due exactly now.
  private const double Tolerance = 1e-6;

  private readonly double _rate;
  private readonly SearchLoadPattern _pattern;

  /// <summary>Creates the plan.</summary>
  /// <param name="rate">User searches per minute (on average, for a wave).</param>
  /// <param name="pattern">How the rate changes.</param>
  /// <param name="maxInFlight">The most user searches running at once.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="rate"/> isn't positive or <paramref name="maxInFlight"/> is below 1.</exception>
  public SearchLoadPlan(double rate, SearchLoadPattern pattern, int maxInFlight)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
    ArgumentOutOfRangeException.ThrowIfLessThan(maxInFlight, 1);
    _rate = rate;
    _pattern = pattern;
    MaxInFlight = maxInFlight;
  }

  /// <summary>The most user searches running at once; those due beyond it are skipped, so a slow API isn't flooded.</summary>
  public int MaxInFlight { get; }

  /// <summary>The searches per minute at a moment of the run.</summary>
  public double RateAt(TimeSpan elapsed) =>
    _pattern == SearchLoadPattern.Steady ? _rate : _rate * (1 + (WaveHeight * Math.Sin(AngleAt(elapsed))));

  /// <summary>How many searches should have started by a moment of the run: the rate summed up until then, rounded down.</summary>
  public long DueBy(TimeSpan elapsed)
  {
    double minutes = elapsed.TotalMinutes;
    if (_pattern == SearchLoadPattern.Wave)
    {
      minutes += WaveHeight * WavePeriod.TotalMinutes / (2 * Math.PI) * (1 - Math.Cos(AngleAt(elapsed)));
    }

    return (long)Math.Floor((_rate * minutes) + Tolerance);
  }

  private static double AngleAt(TimeSpan elapsed) => 2 * Math.PI * (elapsed / WavePeriod);
}