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
    chart.XAxes =
    [
      new Axis
      {
        Labeler = value => new DateTime((long)Math.Max(0, value)).ToString("HH:mm", CultureInfo.InvariantCulture),
        UnitWidth = TimeSpan.FromSeconds(5).Ticks,
        MinStep = TimeSpan.FromMinutes(1).Ticks,
        LabelsPaint = Paint(colors.Text),
        TextSize = TextSize,
      },
    ];
    chart.YAxes = [CountAxis(colors, points.Select(p => Math.Max(p.IndexBacklog, Math.Max(p.JobsWaiting, p.JobsRunning))))];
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
    return values.DefaultIfEmpty(0).Max() < SmallestCountTop ? SmallestCountTop : null;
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