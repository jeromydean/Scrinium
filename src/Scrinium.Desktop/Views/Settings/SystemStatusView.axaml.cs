using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Settings;

/// <summary>The System status page (ADMIN-1); draws its charts (CHART-1) when the view model's data or the theme changes.</summary>
public sealed partial class SystemStatusView : UserControl
{
  private SystemHealthViewModel? _viewModel;

  public SystemStatusView()
  {
    InitializeComponent();
    ActualThemeVariantChanged += (_, _) => DrawAll();
  }

  /// <summary>Scrolls the Services list into view (a problem's Show services).</summary>
  public void ScrollToServices() => ServicesCard.BringIntoView();

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    if (_viewModel is not null)
    {
      _viewModel.LivePoints.CollectionChanged -= OnLivePointsChanged;
      _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    _viewModel = DataContext as SystemHealthViewModel;
    if (_viewModel is not null)
    {
      _viewModel.LivePoints.CollectionChanged += OnLivePointsChanged;
      _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    DrawAll();
  }

  private void OnLivePointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => DrawLive();

  private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SystemHealthViewModel.UploadDays))
    {
      DrawUploads();
    }
    else if (e.PropertyName == nameof(SystemHealthViewModel.StageTimes))
    {
      DrawStageTimes();
    }
    else if (e.PropertyName == nameof(SystemHealthViewModel.SearchPoints))
    {
      DrawSearches();
    }
  }

  private void DrawAll()
  {
    DrawLive();
    DrawSearches();
    DrawUploads();
    DrawStageTimes();
  }

  private void DrawLive()
  {
    if (_viewModel is not null)
    {
      HealthCharts.ShowLive(LiveChart, _viewModel.LivePoints, ChartColors.Of(this));
    }
  }

  private void DrawSearches()
  {
    if (_viewModel is not null)
    {
      ChartColors colors = ChartColors.Of(this);
      HealthCharts.ShowSearchCounts(SearchCountChart, _viewModel.SearchPoints, colors);
      HealthCharts.ShowSearchTimes(SearchTimeChart, _viewModel.SearchPoints, colors);
    }
  }

  private void DrawUploads()
  {
    if (_viewModel is not null)
    {
      HealthCharts.ShowUploads(UploadsChart, _viewModel.UploadDays, ChartColors.Of(this));
    }
  }

  private void DrawStageTimes()
  {
    if (_viewModel is not null)
    {
      HealthCharts.ShowStageTimes(StageTimesChart, _viewModel.StageTimes, ChartColors.Of(this));
    }
  }
}