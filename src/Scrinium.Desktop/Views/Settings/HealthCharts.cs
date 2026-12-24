using System.Globalization;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Avalonia;
using LiveChartsCore.SkiaSharpView.Painting;
using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;
using SkiaSharp;

namespace Scrinium.Desktop.Views.Settings;

/// <summary>
/// Draws the System status page's charts with LiveCharts2 (CHART-1) from the view model's plain records; the only
/// place that knows the library. No animations, so a chart is complete as soon as it is drawn.
/// </summary>
public static class HealthCharts
{
  private const float TextSize = 11;

  // Above the numbers LiveCharts gives the other series by itself.
  private const int SearchesOnTop = 10_000;

  // The API counts searches in buckets this long.
  private static readonly TimeSpan SearchBucket = TimeSpan.FromSeconds(10);

  /// <summary>The live chart: the search index backlog and the jobs waiting and running, over time.</summary>
  public static void ShowLive(CartesianChart chart, IReadOnlyList<LivePoint> points, ChartColors colors)
  {
    ArgumentNullException.ThrowIfNull(chart);
    ArgumentNullException.ThrowIfNull(points);
    ArgumentNullException.ThrowIfNull(colors);
    Prepare(chart, colors);
    chart.Series =
    [
      Line("Search index backlog", points.Select(p => new DateTimePoint(p.LocalAt, p.IndexBacklog)), colors.Accent),
      Line("Jobs waiting", points.Select(p => new DateTimePoint(p.LocalAt, p.JobsWaiting)), colors.Warning),
      Line("Jobs running", points.Select(p => new DateTimePoint(p.LocalAt, p.JobsRunning)), colors.Success),
    ];
    chart.XAxes = [TimeAxis(colors, TimeSpan.FromSeconds(5))];
    chart.YAxes = [CountAxis(colors, points.Select(p => Math.Max(p.IndexBacklog, Math.Max(p.JobsWaiting, p.JobsRunning))))];
  }

  /// <summary>The searches, filter counts and failures per minute (ADMIN-4), over time.</summary>
  public static void ShowSearchCounts(CartesianChart chart, IReadOnlyList<SearchActivityPoint> points, ChartColors colors)
  {
    ArgumentNullException.ThrowIfNull(chart);
    ArgumentNullException.ThrowIfNull(points);
    ArgumentNullException.ThrowIfNull(colors);
    Prepare(chart, colors);
    LineSeries<DateTimePoint> searches = SearchLine("Searches", points, p => p.SearchesPerMinute, colors.Accent);
    // The desktop asks for filter counts after every search, so the two lines often coincide: the searches are drawn
    // on top of a wider line, and both show.
    searches.ZIndex = SearchesOnTop;
    chart.Series =
    [
      searches,
      SearchLine("Filter counts", points, p => p.FilterCountsPerMinute, colors.Success, thickness: 5),
      SearchLine("Failed", points, p => p.FailedPerMinute, colors.Error),
    ];
    chart.XAxes = [TimeAxis(colors, SearchBucket)];
    chart.YAxes =
    [
      ValueAxis(
        colors,
        value => value.ToString("#,0.#", CultureInfo.InvariantCulture),
        AxisTop(points.Select(p => Math.Max(p.SearchesPerMinute, Math.Max(p.FilterCountsPerMinute, p.FailedPerMinute))), SmallestCountTop)),
    ];
  }

  /// <summary>A search's average time per layer, and a filter count's (ADMIN-4), over time; a gap where there was nothing to average.</summary>
  public static void ShowSearchTimes(CartesianChart chart, IReadOnlyList<SearchActivityPoint> points, ChartColors colors)
  {
    ArgumentNullException.ThrowIfNull(chart);
    ArgumentNullException.ThrowIfNull(points);
    ArgumentNullException.ThrowIfNull(colors);
    Prepare(chart, colors);
    chart.Series =
    [
      SearchLine("API request", points, p => p.RequestMs, colors.Accent),
      SearchLine("OpenSearch round trip", points, p => p.OpenSearchMs, colors.Warning),
      SearchLine("Inside OpenSearch", points, p => p.TookMs, colors.Text, thickness: 1),
      SearchLine("Filter counts", points, p => p.FilterCountsMs, colors.Success),
    ];
    chart.XAxes = [TimeAxis(colors, SearchBucket)];
    chart.YAxes =
    [
      ValueAxis(
        colors,
        value => value.ToString("#,0.#", CultureInfo.InvariantCulture) + " ms",
        AxisTop(points.SelectMany(p => (double?[])[p.RequestMs, p.OpenSearchMs, p.TookMs, p.FilterCountsMs]).OfType<double>(), SmallestTimeTop)),
    ];
  }

  /// <summary>Uploads per day: done and failed, stacked.</summary>
  public static void ShowUploads(CartesianChart chart, IReadOnlyList<UploadDayStats> days, ChartColors colors)
  {
    ArgumentNullException.ThrowIfNull(chart);
    ArgumentNullException.ThrowIfNull(days);
    ArgumentNullException.ThrowIfNull(colors);
    Prepare(chart, colors);
    chart.Series =
    [
      Stacked("Done", days.Select(d => d.Done), colors.Success),
      Stacked("Failed", days.Select(d => d.Failed), colors.Error),
      Stacked("Running", days.Select(d => d.Running), colors.Accent),
    ];
    chart.XAxes =
    [
      new Axis
      {
        Labels = days.Select(d => d.Day.ToString("d MMM", CultureInfo.InvariantCulture)).ToArray(),
        LabelsPaint = Paint(colors.Text),
        TextSize = TextSize,
        LabelsRotation = 0,
      },
    ];
    chart.YAxes = [CountAxis(colors, days.Select(d => d.Done + d.Failed + d.Running))];
  }

  /// <summary>Time per stage: the median and the 95th percentile, in seconds.</summary>
  public static void ShowStageTimes(CartesianChart chart, IReadOnlyList<StageTimeStats> stages, ChartColors colors)
  {
    ArgumentNullException.ThrowIfNull(chart);
    ArgumentNullException.ThrowIfNull(stages);
    ArgumentNullException.ThrowIfNull(colors);
    Prepare(chart, colors);
    chart.Series =
    [
      new ColumnSeries<double> { Name = "Median", Values = stages.Select(s => s.MedianSeconds).ToArray(), Fill = Paint(colors.Accent), Stroke = null, MaxBarWidth = 22 },
      new ColumnSeries<double> { Name = "95th percentile", Values = stages.Select(s => s.P95Seconds).ToArray(), Fill = Paint(colors.Warning), Stroke = null, MaxBarWidth = 22 },
    ];
    chart.XAxes =
    [
      new Axis
      {
        Labels = stages.Select(s => HealthText.Stage(s.Stage)).ToArray(),
        LabelsPaint = Paint(colors.Text),
        TextSize = TextSize,
      },
    ];
    chart.YAxes =
    [
      new Axis
      {
        MinLimit = 0,
        Labeler = value => HealthText.Seconds(value),
        LabelsPaint = Paint(colors.Text),
        SeparatorsPaint = Paint(colors.Grid),
        TextSize = TextSize,
      },
    ];
  }

  private static void Prepare(CartesianChart chart, ChartColors colors)
  {
    chart.AnimationsSpeed = TimeSpan.Zero;
    chart.LegendPosition = LegendPosition.Bottom;
    chart.LegendTextPaint = Paint(colors.Text);
    chart.LegendTextSize = TextSize;
    chart.TooltipPosition = TooltipPosition.Top;
  }

  /// <summary>
  /// The smallest top a count axis gets: with only small counts (or none, all zero) the axis still
  /// shows a scale instead of collapsing onto 0.
  /// </summary>
  public const int SmallestCountTop = 5;

  /// <summary>Returns the count axis's fixed top for these values: <see cref="SmallestCountTop"/> when every one is below it, else <c>null</c> (the chart fits them).</summary>
  /// <param name="values">The counts the chart shows (stacked columns as their sums).</param>
  public static double? CountTop(IEnumerable<int> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    return AxisTop(values.Select(v => (double)v), SmallestCountTop);
  }

  /// <summary>The smallest top of an axis of milliseconds.</summary>
  public const int SmallestTimeTop = 10;

  /// <summary>Returns an axis's fixed top: <paramref name="smallest"/> when every value is below it, else <c>null</c> (the chart fits them).</summary>
  public static double? AxisTop(IEnumerable<double> values, double smallest)
  {
    ArgumentNullException.ThrowIfNull(values);
    return values.DefaultIfEmpty(0).Max() < smallest ? smallest : null;
  }

  private static Axis TimeAxis(ChartColors colors, TimeSpan pointEvery) => new()
  {
    Labeler = value => new DateTime((long)Math.Max(0, value)).ToString("HH:mm", CultureInfo.InvariantCulture),
    UnitWidth = pointEvery.Ticks,
    MinStep = TimeSpan.FromMinutes(1).Ticks,
    LabelsPaint = Paint(colors.Text),
    TextSize = TextSize,
  };

  private static Axis ValueAxis(ChartColors colors, Func<double, string> labeler, double? top) => new()
  {
    MinLimit = 0,
    MaxLimit = top,
    Labeler = labeler,
    LabelsPaint = Paint(colors.Text),
    SeparatorsPaint = Paint(colors.Grid),
    TextSize = TextSize,
  };

  private static LineSeries<DateTimePoint> SearchLine(string name, IReadOnlyList<SearchActivityPoint> points, Func<SearchActivityPoint, double?> value, SKColor color, float thickness = 2)
  {
    LineSeries<DateTimePoint> line = Line(name, points.Select(p => new DateTimePoint(p.LocalAt, value(p))), color);
    line.Stroke = new SolidColorPaint(color) { StrokeThickness = thickness };
    // Smaller dots than the live chart's: up to 180 of them in half its width.
    line.GeometrySize = 3;
    return line;
  }

  private static Axis CountAxis(ChartColors colors, IEnumerable<int> values) => new()
  {
    MinLimit = 0,
    MaxLimit = CountTop(values),
    MinStep = 1,
    Labeler = value => value.ToString("N0", CultureInfo.InvariantCulture),
    LabelsPaint = Paint(colors.Text),
    SeparatorsPaint = Paint(colors.Grid),
    TextSize = TextSize,
  };

  private static LineSeries<DateTimePoint> Line(string name, IEnumerable<DateTimePoint> values, SKColor color) => new()
  {
    Name = name,
    Values = values.ToArray(),
    Stroke = new SolidColorPaint(color) { StrokeThickness = 2 },
    Fill = null,
    // A dot on each poll, so the first one shows before there is a line.
    GeometrySize = 5,
    GeometryStroke = null,
    GeometryFill = new SolidColorPaint(color),
    LineSmoothness = 0,
  };

  private static StackedColumnSeries<int> Stacked(string name, IEnumerable<int> values, SKColor color) => new()
  {
    Name = name,
    Values = values.ToArray(),
    Fill = Paint(color),
    Stroke = null,
    MaxBarWidth = 18,
  };

  private static SolidColorPaint Paint(SKColor color) => new(color);
}