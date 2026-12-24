using System.Globalization;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One bar of the uploads histogram under Uploaded (POC-6): the period it covers and how many documents were uploaded
/// in it. Clicking it sets the Uploaded range to <see cref="Range(DateOnly, HistogramPeriod)"/>.
/// </summary>
/// <param name="Start">The period's first day (a Monday for a week, the 1st for a month).</param>
/// <param name="Count">How many documents were uploaded in the period.</param>
/// <param name="Period">The period's length.</param>
public sealed record UploadHistogramBar(DateOnly Start, long Count, HistogramPeriod Period)
{
  private const string DayFormat = "d MMM yyyy";

  /// <summary>The period's last day.</summary>
  public DateOnly End => Range(Start, Period).To;

  /// <summary>"18 Dec 2026", "Week of 14 Dec 2026" or "Dec 2026".</summary>
  public string Label => Period switch
  {
    HistogramPeriod.Week => "Week of " + Start.ToString(DayFormat, CultureInfo.InvariantCulture),
    HistogramPeriod.Month => Start.ToString("MMM yyyy", CultureInfo.InvariantCulture),
    _ => Start.ToString(DayFormat, CultureInfo.InvariantCulture),
  };

  /// <summary>The bar's tooltip: "18 Dec 2026: 34 documents".</summary>
  public string ToolTip => Label + ": " + FacetCountText.Documents(Count);

  /// <summary>
  /// The days a bar covers: the day itself, the week from its Monday to Sunday, or the month from the 1st to its last
  /// day. A week's or month's <paramref name="start"/> is taken as given (OpenSearch starts them on a Monday and the 1st).
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="period"/> isn't a known period.</exception>
  public static (DateOnly From, DateOnly To) Range(DateOnly start, HistogramPeriod period) => period switch
  {
    HistogramPeriod.Day => (start, start),
    HistogramPeriod.Week => (start, start.AddDays(6)),
    HistogramPeriod.Month => (start, start.AddMonths(1).AddDays(-1)),
    _ => throw new ArgumentOutOfRangeException(nameof(period), period, "Unknown histogram period."),
  };

  /// <summary>Reads the API's interval (<c>day</c>, <c>week</c>, <c>month</c>), or <c>null</c> for anything else.</summary>
  public static HistogramPeriod? ParsePeriod(string? interval) => interval switch
  {
    "day" => HistogramPeriod.Day,
    "week" => HistogramPeriod.Week,
    "month" => HistogramPeriod.Month,
    _ => null,
  };

  /// <summary>The bars of a facets answer's histogram; none when its interval is unknown.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="histogram"/> is null.</exception>
  public static IReadOnlyList<UploadHistogramBar> From(FacetHistogram histogram)
  {
    ArgumentNullException.ThrowIfNull(histogram);
    return ParsePeriod(histogram.Interval) is HistogramPeriod period
      ? histogram.Buckets.Select(b => new UploadHistogramBar(b.Start, b.Count, period)).ToList()
      : [];
  }

  /// <summary>
  /// The histogram's accessible name: "Uploads per day, 1 Dec to 30 Dec 2026; most on 18 Dec, 52", or "…; none" when
  /// every bar is 0. Empty without bars.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="bars"/> is null.</exception>
  public static string Describe(IReadOnlyList<UploadHistogramBar> bars)
  {
    ArgumentNullException.ThrowIfNull(bars);
    if (bars.Count == 0)
    {
      return string.Empty;
    }

    HistogramPeriod period = bars[0].Period;
    DateOnly from = bars[0].Start;
    DateOnly to = bars[^1].End;
    string fromText = from.ToString(from.Year == to.Year ? "d MMM" : DayFormat, CultureInfo.InvariantCulture);
    string span = string.Format(
      CultureInfo.InvariantCulture,
      "Uploads per {0}, {1} to {2}",
      period.ToString().ToLowerInvariant(),
      fromText,
      to.ToString(DayFormat, CultureInfo.InvariantCulture));
    UploadHistogramBar most = bars.MaxBy(b => b.Count) ?? bars[0];
    if (most.Count == 0)
    {
      return span + "; none";
    }

    string when = period switch
    {
      HistogramPeriod.Week => "in the week of " + most.Start.ToString("d MMM", CultureInfo.InvariantCulture),
      HistogramPeriod.Month => "in " + most.Start.ToString("MMM yyyy", CultureInfo.InvariantCulture),
      _ => "on " + most.Start.ToString("d MMM", CultureInfo.InvariantCulture),
    };
    return span + "; most " + when + ", " + most.Count.ToString("N0", CultureInfo.CurrentCulture);
  }
}