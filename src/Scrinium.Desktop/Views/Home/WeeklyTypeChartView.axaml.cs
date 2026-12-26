using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LiveChartsCore.Drawing;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Scrinium.Client.Home;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Settings;
using SkiaSharp;

namespace Scrinium.Desktop.Views.Home;

/// <summary>
/// Home's chart (UI-23a): one stacked column per week (or per day with little history), a legend, a tooltip per column
/// and clicks on segments. The columns grow once, the first time they are shown after signing in; <see cref="IsAnimated"/>
/// turns that off.
/// </summary>
public sealed partial class WeeklyTypeChartView : UserControl
{
  /// <summary>The data to draw; <c>null</c> for none.</summary>
  public static readonly StyledProperty<WeeklyTypeChart?> ChartProperty =
    AvaloniaProperty.Register<WeeklyTypeChartView, WeeklyTypeChart?>(nameof(Chart));

  /// <summary>Whether the columns may grow.</summary>
  public static readonly StyledProperty<bool> IsAnimatedProperty =
    AvaloniaProperty.Register<WeeklyTypeChartView, bool>(nameof(IsAnimated), defaultValue: true);

  private const float TextSize = 11;
  private const double TipGap = 12;
  private static readonly TimeSpan Growth = TimeSpan.FromMilliseconds(600);

  private bool _hasGrown;
  private int _tipColumn = -1;

  public WeeklyTypeChartView()
  {
    InitializeComponent();
    ActualThemeVariantChanged += (_, _) => Draw();

    // The chart handles its own pointer events, so these look first.
    Plot.AddHandler(PointerPressedEvent, OnPlotPressed, RoutingStrategies.Tunnel);
    Plot.AddHandler(PointerMovedEvent, OnPlotMoved, RoutingStrategies.Tunnel);
    Plot.PointerExited += (_, _) => HideTip();
    Draw();
  }

  /// <summary>Raised when a segment is clicked.</summary>
  public event EventHandler<ChartSegment>? SegmentClicked;

  /// <summary>The data to draw; <c>null</c> for none.</summary>
  public WeeklyTypeChart? Chart
  {
    get => GetValue(ChartProperty);
    set => SetValue(ChartProperty, value);
  }

  /// <summary>Whether the columns may grow.</summary>
  public bool IsAnimated
  {
    get => GetValue(IsAnimatedProperty);
    set => SetValue(IsAnimatedProperty, value);
  }

  /// <summary>Whether the last drawing let the columns grow.</summary>
  public bool IsGrowing => Plot.AnimationsSpeed > TimeSpan.Zero;

  /// <summary><c>true</c> once the chart is laid out, so clicks find its segments.</summary>
  public bool IsLaidOut => Plot.CoreChart is { DrawMarginSize: { Width: > 0, Height: > 0 } };

  /// <summary>Returns the segment at a point of this control, or <c>null</c> where there is none.</summary>
  public ChartSegment? SegmentAt(Point point)
  {
    if (ColumnAt(point) is not int column || Chart is not { } chart || this.TranslatePoint(point, Plot) is not Point at)
    {
      return null;
    }

    double value = Plot.ScalePixelsToData(new LvcPointD(at.X, at.Y)).Y;
    double bottom = 0;
    for (int i = 0; i < chart.Series.Count; i++)
    {
      double top = bottom + chart.Series[i].Values[column];
      if (value >= bottom && value < top)
      {
        return new ChartSegment(i, column);
      }

      bottom = top;
    }

    return null;
  }

  /// <summary>Returns the middle of a segment, in this control's coordinates; <c>null</c> before the chart is laid out or for an empty one.</summary>
  public Point? PointOf(ChartSegment segment)
  {
    if (!IsLaidOut || Chart is not { } chart || chart.Series[segment.Series].Values[segment.Column] == 0)
    {
      return null;
    }

    double middle = chart.Series.Take(segment.Series).Sum(s => s.Values[segment.Column]) + (chart.Series[segment.Series].Values[segment.Column] / 2.0);
    LvcPointD pixel = Plot.ScaleDataToPixels(new LvcPointD(segment.Column, middle));
    return Plot.TranslatePoint(new Point(pixel.X, pixel.Y), this);
  }

  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);
    if (change.Property == ChartProperty)
    {
      if (Chart is null)
      {
        // Signed out: the next person sees the columns grow once too.
        _hasGrown = false;
      }

      Draw();
    }
  }

  private int? ColumnAt(Point point)
  {
    if (!IsLaidOut || Chart is not { } chart || this.TranslatePoint(point, Plot) is not Point at)
    {
      return null;
    }

    LvcPoint start = Plot.CoreChart.DrawMarginLocation;
    LvcSize size = Plot.CoreChart.DrawMarginSize;
    if (at.X < start.X || at.X > start.X + size.Width || at.Y < start.Y || at.Y > start.Y + size.Height)
    {
      return null;
    }

    int column = (int)Math.Round(Plot.ScalePixelsToData(new LvcPointD(at.X, at.Y)).X);
    return column >= 0 && column < chart.Starts.Count ? column : null;
  }

  private void OnPlotPressed(object? sender, PointerPressedEventArgs e)
  {
    if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && SegmentAt(e.GetPosition(this)) is ChartSegment segment)
    {
      HideTip();
      e.Handled = true;
      SegmentClicked?.Invoke(this, segment);
    }
  }

  private void OnPlotMoved(object? sender, PointerEventArgs e)
  {
    Point point = e.GetPosition(this);
    Cursor = SegmentAt(point) is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
    if (ColumnAt(point) is int column)
    {
      ShowTip(column);
    }
    else
    {
      HideTip();
    }
  }

  private void HideTip()
  {
    Tip.IsVisible = false;
    _tipColumn = -1;
  }

  private void ShowTip(int column)
  {
    if (Chart is not { } chart || column == _tipColumn)
    {
      return;
    }

    _tipColumn = column;
    TipRows.Children.Clear();
    TipRows.Children.Add(new TextBlock { Text = chart.LabelOf(column), Classes = { "small" }, FontWeight = FontWeight.SemiBold });

    // Top to bottom, like the column.
    foreach (WeeklyTypeSeries series in chart.IsDaily ? [] : chart.Series.Reverse())
    {
      TipRows.Children.Add(TipRow(series, series.Name, series.Values[column]));
    }

    TipRows.Children.Add(TipRow(null, chart.IsDaily ? WeeklyTypeChart.DocumentsName : "Total", chart.TotalOf(column)));
    Tip.IsVisible = true;
    Tip.Measure(Size.Infinity);

    // Beside the column, on the side with room.
    double x = Plot.ScaleDataToPixels(new LvcPointD(column, 0)).X;
    double half = Plot.CoreChart.DrawMarginSize.Width / chart.Starts.Count / 2;
    double left = x + half + TipGap + Tip.DesiredSize.Width <= Plot.Bounds.Width ? x + half + TipGap : x - half - TipGap - Tip.DesiredSize.Width;
    Canvas.SetLeft(Tip, Math.Max(0, left));
    Canvas.SetTop(Tip, 0);
  }

  private static Grid TipRow(WeeklyTypeSeries? series, string name, long count)
  {
    TextBlock label = new() { Text = name, Classes = { "small" }, FontWeight = series is null ? FontWeight.SemiBold : FontWeight.Normal };
    TextBlock value = new() { Text = FacetCountText.Of(count), Classes = { "small" }, FontWeight = label.FontWeight, Margin = new Thickness(16, 0, 0, 0) };
    Grid row = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
    if (series is not null)
    {
      row.Children.Add(Swatch(series));
    }

    Grid.SetColumn(label, 1);
    Grid.SetColumn(value, 2);
    row.Children.Add(label);
    row.Children.Add(value);
    return row;
  }

  private static Rectangle Swatch(WeeklyTypeSeries series)
  {
    Rectangle swatch = new() { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 0, 6, 0) };
    swatch.Bind(Shape.FillProperty, swatch.GetResourceObservable(BrushKey(series)));
    return swatch;
  }

  private static string BrushKey(WeeklyTypeSeries series) =>
    series.ColorSlot is int slot ? string.Create(CultureInfo.InvariantCulture, $"ScChart{slot + 1}Brush") : "ScChartOtherBrush";

  private void Draw()
  {
    HideTip();
    WeeklyTypeChart? chart = Chart;
    AutomationProperties.SetName(this, chart?.Describe());
    bool grows = IsAnimated && !_hasGrown && chart is { IsEmpty: false };
    _hasGrown |= grows;
    Plot.AnimationsSpeed = grows ? Growth : TimeSpan.Zero;
    Plot.LegendPosition = LegendPosition.Hidden;
    Plot.TooltipPosition = TooltipPosition.Hidden;

    ChartColors colors = ChartColors.Of(this);
    SKColor card = ChartColors.Read(this, "ScCardBackgroundBrush", SKColors.White);
    IReadOnlyList<WeeklyTypeSeries> series = chart?.Series ?? [];
    Plot.Series = series.Select(s => Column(s, ChartColors.Read(this, BrushKey(s), SKColors.Gray), card)).ToArray();

    int columns = chart?.Starts.Count ?? 0;
    Plot.XAxes =
    [
      new Axis
      {
        MinLimit = -0.5,
        MaxLimit = Math.Max(1, columns) - 0.5,
        // Every second column, the last one included.
        CustomSeparators = Enumerable.Range(0, columns).Where(i => i % 2 == (columns - 1) % 2).Select(i => (double)i).ToArray(),
        Labeler = value => value >= 0 && value < columns && chart is not null ? chart.Starts[(int)value].ToString("d MMM", CultureInfo.InvariantCulture) : string.Empty,
        LabelsPaint = new SolidColorPaint(colors.Text),
        SeparatorsPaint = null,
        TextSize = TextSize,
      },
    ];
    ChartScale scale = ChartScale.For(Enumerable.Range(0, columns).Select(i => chart?.TotalOf(i) ?? 0).DefaultIfEmpty(0).Max());
    Plot.YAxes =
    [
      new Axis
      {
        MinLimit = 0,
        MaxLimit = scale.Top,
        CustomSeparators = scale.Lines(),
        Labeler = value => value.ToString("N0", CultureInfo.CurrentCulture),
        LabelsPaint = new SolidColorPaint(colors.Text),
        SeparatorsPaint = new SolidColorPaint(colors.Grid),
        TextSize = TextSize,
      },
    ];

    Legend.Children.Clear();
    foreach (WeeklyTypeSeries s in chart is { IsDaily: false } ? series : [])
    {
      Legend.Children.Add(new StackPanel
      {
        Orientation = Avalonia.Layout.Orientation.Horizontal,
        Margin = new Thickness(0, 0, 18, 0),
        Children = { Swatch(s), new TextBlock { Text = s.Name, Classes = { "small" } } },
      });
    }
  }

  // Empty segments are left out, or their outline would show as a line.
  private static StackedColumnSeries<long?> Column(WeeklyTypeSeries series, SKColor color, SKColor card) => new()
  {
    Name = series.Name,
    Values = series.Values.Select(v => v == 0 ? (long?)null : v).ToArray(),
    Fill = new SolidColorPaint(color),
    Stroke = new SolidColorPaint(card) { StrokeThickness = 1.5f },
    MaxBarWidth = 24,
    Rx = 0,
    Ry = 0,
  };
}