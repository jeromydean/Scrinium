using Avalonia.Controls;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Home;

/// <summary>Home (UI-23a). Its data context is the <see cref="HomeViewModel"/>.</summary>
public sealed partial class HomeView : UserControl
{
  /// <summary>Below this width Recently added and Your uploads are stacked.</summary>
  public const double StackBelow = 1100;

  private bool? _isStacked;

  public HomeView()
  {
    InitializeComponent();
    HomeChart.SegmentClicked += (_, segment) => (DataContext as HomeViewModel)?.OpenSegment(segment.Series, segment.Column);
    SizeChanged += (_, e) => Arrange(e.NewSize.Width < StackBelow);
    Arrange(isStacked: false);
  }

  private void Arrange(bool isStacked)
  {
    if (_isStacked == isStacked)
    {
      return;
    }

    _isStacked = isStacked;
    HomeLowerRow.ColumnDefinitions = new ColumnDefinitions(isStacked ? "*" : "2.04*,*");
    HomeLowerRow.RowDefinitions = new RowDefinitions(isStacked ? "Auto,Auto" : "Auto");
    Grid.SetColumn(HomeUploadsCard, isStacked ? 0 : 1);
    Grid.SetRow(HomeUploadsCard, isStacked ? 1 : 0);
  }
}