using System.ComponentModel;
using Avalonia;
using Avalonia.Threading;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views;

// UI-44: the filters are an overlay of the window, not part of the dock: a popup as wide as the area under the top bar.
public sealed partial class MainWindow
{
  /// <summary>The most of the area under the top bar the filters cover; they scroll beyond it (UI-44).</summary>
  public const double FiltersShare = 0.7;

  private SidePanelState? _filters;
  private OutsidePressWatcher? _filtersOutsidePress;
  private bool _filtersWereOpen;

  /// <summary>Returns the filters' greatest height (UI-44).</summary>
  /// <param name="areaHeight">The height of the area under the top bar; 0 before it is laid out.</param>
  public static double FiltersMaxHeight(double areaHeight) =>
    areaHeight > 0 ? areaHeight * FiltersShare : double.PositiveInfinity;

  private void FollowFilters(MainWindowViewModel? viewModel)
  {
    if (_filters is not null)
    {
      _filters.PropertyChanged -= OnFiltersChanged;
      _filtersOutsidePress?.Stop();
      FilterFlyout.IsOpen = false;
    }

    _filters = viewModel?.Search.Filters.Panel;
    _filtersOutsidePress = null;
    if (_filters is { } filters)
    {
      filters.PropertyChanged += OnFiltersChanged;
      _filtersOutsidePress = new OutsidePressWatcher(FilterPanelArea, filters, () => filters.Dismiss());
    }

    UpdateFilterFlyout();
  }

  // The focus rules (UI-38): opening moves the focus into the panel; its toggle closing it moves the focus to the results.
  // A click elsewhere leaves the focus where it put it.
  private void OnFiltersChanged(object? sender, PropertyChangedEventArgs e)
  {
    bool wasOpen = _filtersWereOpen;
    UpdateFilterFlyout();
    if (_filters is not { } filters || wasOpen == _filtersWereOpen)
    {
      return;
    }

    if (_filtersWereOpen)
    {
      Dispatcher.UIThread.Post(() => FilterPanelArea.Focus(), DispatcherPriority.Input);
      return;
    }

    // Looked at when it runs: by then a press elsewhere has put the focus where it belongs.
    Dispatcher.UIThread.Post(() =>
    {
      if (SidePanel.IsToggleFocused(this, filters))
      {
        _searchView.FocusResults();
      }
    }, DispatcherPriority.Input);
  }

  private void UpdateFilterFlyout()
  {
    _filtersWereOpen = _filters?.IsOpen == true;
    UpdateFilterFlyoutSize();
    FilterFlyout.IsOpen = _filtersWereOpen;
    _filtersOutsidePress?.Update();
  }

  private void UpdateFilterFlyoutSize()
  {
    Size area = ContentArea.Bounds.Size;
    FilterFlyoutArea.Width = area.Width;

    // Also on the popup itself: without a width of its own, Avalonia limits it to the main screen's width in that screen's
    // scaling, which is too narrow for a window maximized on a second screen with less scaling.
    FilterFlyout.Width = area.Width > 0 ? area.Width : double.NaN;
    FilterPanelArea.FiltersPanel.MaxHeight = FiltersMaxHeight(area.Height);
  }

  // Escape: closes the filters, or the quick filter row's list (UI-46), and moves the focus to the results.
  private bool CloseFilterFlyout()
  {
    if (ViewModel?.Search.DismissFilters() != true)
    {
      return false;
    }

    _searchView.FocusResults();
    return true;
  }
}