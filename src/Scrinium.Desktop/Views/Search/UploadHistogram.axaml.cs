using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using LiveChartsCore;
using LiveChartsCore.Kernel;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Settings;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The uploads histogram (POC-6): one column per <see cref="UploadHistogramBar"/>, with its tooltip ("18 Dec 2026: 34
/// documents"); a click on a column runs <see cref="BarCommand"/> with its bar.
/// </summary>
public sealed partial class UploadHistogram : UserControl
{
  /// <summary>The bars to draw.</summary>
  public static readonly StyledProperty<IReadOnlyList<UploadHistogramBar>?> BarsProperty =
    AvaloniaProperty.Register<UploadHistogram, IReadOnlyList<UploadHistogramBar>?>(nameof(Bars));

  /// <summary>Runs with the clicked bar.</summary>
  public static readonly StyledProperty<ICommand?> BarCommandProperty =
    AvaloniaProperty.Register<UploadHistogram, ICommand?>(nameof(BarCommand));

  public UploadHistogram()
  {
    InitializeComponent();
    ActualThemeVariantChanged += (_, _) => Draw();
    Chart.DataPointerDown += OnDataPointerDown;
    Draw();
  }

  /// <summary>The bars to draw.</summary>
  public IReadOnlyList<UploadHistogramBar>? Bars
  {
    get => GetValue(BarsProperty);
    set => SetValue(BarsProperty, value);
  }

  /// <summary>Runs with the clicked bar.</summary>
  public ICommand? BarCommand
  {
    get => GetValue(BarCommandProperty);
    set => SetValue(BarCommandProperty, value);
  }

  /// <summary>Runs <see cref="BarCommand"/> for the bar at <paramref name="index"/>, as a click on its column does.</summary>
  public void ClickBar(int index)
  {
    IReadOnlyList<UploadHistogramBar> bars = Bars ?? [];
    if (index >= 0 && index < bars.Count && BarCommand is { } command && command.CanExecute(bars[index]))
    {
      command.Execute(bars[index]);
    }
  }

  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);
    if (change.Property == BarsProperty)
    {
      Draw();
    }
  }

  private void OnDataPointerDown(IChartView chart, IEnumerable<ChartPoint>? points)
  {
    if (points?.FirstOrDefault() is ChartPoint point)
    {
      ClickBar(point.Index);
    }
  }

  private void Draw()
  {
    IReadOnlyList<UploadHistogramBar> bars = Bars ?? [];
    ChartColors colors = ChartColors.Of(this);
    Chart.AnimationsSpeed = TimeSpan.Zero;
    Chart.LegendPosition = LegendPosition.Hidden;
    Chart.TooltipPosition = TooltipPosition.Top;
    Chart.DrawMargin = new Margin(0, 2, 0, 0);
    Chart.Series =
    [
      new ColumnSeries<long>
      {
        Name = "Uploads",
        Values = bars.Select(b => b.Count).ToArray(),
        Fill = new SolidColorPaint(colors.Accent),
        Stroke = null,
        Padding = 1,
        MaxBarWidth = 24,
        YToolTipLabelFormatter = point => point.Index >= 0 && point.Index < bars.Count ? bars[point.Index].ToolTip : string.Empty,
      },
    ];
    Chart.XAxes = [new Axis { IsVisible = false }];
    Chart.YAxes = [new Axis { IsVisible = false, MinLimit = 0, MaxLimit = bars.Any(b => b.Count > 0) ? null : 1 }];
  }
}