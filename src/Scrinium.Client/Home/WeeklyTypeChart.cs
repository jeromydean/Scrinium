using System.Globalization;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Home;

/// <summary>
/// The data of Home's chart (UI-23a): documents added per week, stacked by type, for the last <see cref="WeekCount"/>
/// weeks; or plain daily totals for the last <see cref="DayCount"/> days while there is little history. Pure: built
/// from the facets answers and today's date.
/// </summary>
/// <param name="Starts">Each column's first day, oldest first.</param>
/// <param name="Series">The stacks, bottom first; "Other" last, left out when it is 0 everywhere.</param>
/// <param name="IsDaily">Whether a column is a day instead of a week.</param>
public sealed record WeeklyTypeChart(IReadOnlyList<DateOnly> Starts, IReadOnlyList<WeeklyTypeSeries> Series, bool IsDaily)
{
  /// <summary>How many weeks the chart shows, this one included.</summary>
  public const int WeekCount = 26;

  /// <summary>How many days it shows with little history.</summary>
  public const int DayCount = 28;

  /// <summary>How many types get a stack of their own.</summary>
  public const int TopTypeCount = 4;

  /// <summary>With documents in only this many last weeks, the chart is daily.</summary>
  public const int LittleHistoryWeeks = 4;

  /// <summary>The name of what the top types leave over, documents without a type included.</summary>
  public const string OtherName = "Other";

  /// <summary>The name of the daily chart's only stack.</summary>
  public const string DocumentsName = "Documents";

  private const string DayFormat = "d MMM yyyy";

  /// <summary>The Monday of a day's week, as in the API's histogram.</summary>
  public static DateOnly StartOfWeek(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

  /// <summary>The Monday the chart starts on.</summary>
  public static DateOnly FirstWeek(DateOnly today) => StartOfWeek(today).AddDays(-7 * (WeekCount - 1));

  /// <summary>The first day of the daily chart.</summary>
  public static DateOnly FirstDay(DateOnly today) => today.AddDays(-(DayCount - 1));

  /// <summary>The types that get a stack: the most documents first, ties by name. "No type" is never one of them.</summary>
  /// <param name="counts">Each type's count over the chart's weeks.</param>
  /// <param name="nameOf">A type's name.</param>
  public static IReadOnlyList<Guid> TopTypes(IEnumerable<FacetDocumentType> counts, Func<Guid, string> nameOf)
  {
    ArgumentNullException.ThrowIfNull(counts);
    ArgumentNullException.ThrowIfNull(nameOf);
    return counts
      .Where(c => c is { Id: not null, Count: > 0 })
      .Select(c => (Id: c.Id.GetValueOrDefault(), c.Count))
      .OrderByDescending(c => c.Count)
      .ThenBy(c => nameOf(c.Id), StringComparer.CurrentCultureIgnoreCase)
      .Take(TopTypeCount)
      .Select(c => c.Id)
      .ToList();
  }

  /// <summary>This week's count in the weekly totals.</summary>
  public static long ThisWeek(FacetHistogram totals, DateOnly today) => CountsOf(totals, [StartOfWeek(today)])[0];

  /// <summary>Whether documents were added only in the last <see cref="LittleHistoryWeeks"/> weeks (and in some of them).</summary>
  public static bool HasLittleHistory(FacetHistogram totals, DateOnly today)
  {
    List<long> counts = CountsOf(totals, Weeks(today));
    return counts.Any(c => c > 0) && counts.Take(WeekCount - LittleHistoryWeeks).All(c => c == 0);
  }

  /// <summary>The weekly chart.</summary>
  /// <param name="today">Today, in the user's time zone.</param>
  /// <param name="totals">All documents per week.</param>
  /// <param name="types">The top types' documents per week, in their order.</param>
  public static WeeklyTypeChart Weekly(DateOnly today, FacetHistogram totals, IReadOnlyList<TypeCounts> types)
  {
    ArgumentNullException.ThrowIfNull(types);
    IReadOnlyList<DateOnly> weeks = Weeks(today);
    List<WeeklyTypeSeries> series = types.Select(t => new WeeklyTypeSeries(t.TypeId, t.Name, t.ColorSlot, CountsOf(t.Uploaded, weeks))).ToList();

    // Counts above 3,000 are approximate, so the types can add up to more than the total.
    List<long> other = CountsOf(totals, weeks).Select((total, i) => Math.Max(0, total - series.Sum(s => s.Values[i]))).ToList();
    if (other.Any(c => c > 0))
    {
      series.Add(new WeeklyTypeSeries(null, OtherName, null, other));
    }

    return new WeeklyTypeChart(weeks, series, IsDaily: false);
  }

  /// <summary>The daily chart: one stack with each day's total.</summary>
  /// <param name="today">Today, in the user's time zone.</param>
  /// <param name="totals">All documents per day.</param>
  public static WeeklyTypeChart Daily(DateOnly today, FacetHistogram totals)
  {
    DateOnly first = FirstDay(today);
    List<DateOnly> days = Enumerable.Range(0, DayCount).Select(first.AddDays).ToList();
    return new WeeklyTypeChart(days, [new WeeklyTypeSeries(null, DocumentsName, 0, CountsOf(totals, days))], IsDaily: true);
  }

  /// <summary><c>true</c> when no column has a document.</summary>
  public bool IsEmpty => Series.All(s => s.Values.All(v => v == 0));

  /// <summary>A column's documents, over all stacks.</summary>
  public long TotalOf(int column) => Series.Sum(s => s.Values[column]);

  /// <summary>The days a column covers: Monday to Sunday, or the day.</summary>
  public (DateOnly From, DateOnly To) RangeOf(int column) =>
    UploadHistogramBar.Range(Starts[column], IsDaily ? HistogramPeriod.Day : HistogramPeriod.Week);

  /// <summary>A column's name: "Week of 31 Aug 2026", or "31 Aug 2026"; the last one, still running, adds "so far".</summary>
  public string LabelOf(int column)
  {
    string day = Starts[column].ToString(DayFormat, CultureInfo.InvariantCulture);
    return (IsDaily ? day : "Week of " + day) + (column == Starts.Count - 1 ? ", so far" : string.Empty);
  }

  /// <summary>The chart's accessible name: what it shows, each stack's total and the highest column.</summary>
  public string Describe()
  {
    if (Starts.Count == 0)
    {
      return string.Empty;
    }

    string span = string.Format(
      CultureInfo.InvariantCulture,
      "Documents added per {0}, {1} to {2}",
      IsDaily ? "day" : "week, by type",
      Starts[0].ToString(DayFormat, CultureInfo.InvariantCulture),
      RangeOf(Starts.Count - 1).To.ToString(DayFormat, CultureInfo.InvariantCulture));
    if (IsEmpty)
    {
      return span + "; none";
    }

    int most = Enumerable.Range(0, Starts.Count).MaxBy(TotalOf);
    string stacks = string.Join(", ", Series.Select(s => s.Name + " " + FacetCountText.Of(s.Values.Sum())));
    string peak = (IsDaily ? "on " : "in the week of ") + Starts[most].ToString(DayFormat, CultureInfo.InvariantCulture);
    return span + "; " + stacks + "; most " + peak + ", " + FacetCountText.Of(TotalOf(most));
  }

  private static List<DateOnly> Weeks(DateOnly today)
  {
    DateOnly first = FirstWeek(today);
    return Enumerable.Range(0, WeekCount).Select(i => first.AddDays(7 * i)).ToList();
  }

  // The count of each period; 0 for one the answer doesn't have.
  private static List<long> CountsOf(FacetHistogram histogram, IReadOnlyList<DateOnly> starts)
  {
    ArgumentNullException.ThrowIfNull(histogram);
    Dictionary<DateOnly, long> counts = histogram.Buckets.ToDictionary(b => b.Start, b => b.Count);
    return starts.Select(s => counts.GetValueOrDefault(s)).ToList();
  }
}