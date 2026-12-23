using Avalonia.Controls;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Settings;

/// <summary>The Settings area (ADMIN-1). Its data context is a <see cref="SettingsViewModel"/>.</summary>
public sealed partial class SettingsView : UserControl
{
  private SettingsViewModel? _viewModel;

  public SettingsView()
  {
    InitializeComponent();
  }

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    if (_viewModel is not null)
    {
      _viewModel.ServicesRequested -= OnServicesRequested;
    }

    _viewModel = DataContext as SettingsViewModel;
    if (_viewModel is not null)
    {
      _viewModel.ServicesRequested += OnServicesRequested;
    }
  }

  private void OnServicesRequested(object? sender, EventArgs e) => SystemStatusPage.ScrollToServices();
}