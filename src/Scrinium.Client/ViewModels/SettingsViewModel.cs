using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Health;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The Settings area (ADMIN-1, the rail's Admin): a left navigation with System status and Search index built and the
/// rest planned (UI-22). Only the selected page polls, and only while the area is shown (<see cref="IsShown"/>).
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
  public SettingsViewModel(SystemHealthViewModel systemHealth, SearchIndexViewModel searchIndex)
  {
    ArgumentNullException.ThrowIfNull(systemHealth);
    ArgumentNullException.ThrowIfNull(searchIndex);
    SystemHealth = systemHealth;
    SearchIndex = searchIndex;
    SystemHealth.NavigationRequested += OnNavigationRequested;
  }

  /// <summary>Raised when a button on a page leads to the Processing screen, with the tab to show.</summary>
  public event EventHandler<UploadListFilter>? ProcessingRequested;

  /// <summary>Raised when a problem's button asks to show the Services list (the view scrolls to it).</summary>
  public event EventHandler? ServicesRequested;

  /// <summary>The System status page.</summary>
  public SystemHealthViewModel SystemHealth { get; }

  /// <summary>The Search index page.</summary>
  public SearchIndexViewModel SearchIndex { get; }

  /// <summary>The page shown.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsSystemStatusSelected), nameof(IsSearchIndexSelected))]
  public partial SettingsPage SelectedPage { get; private set; }

  partial void OnSelectedPageChanged(SettingsPage value) => UpdateShown();

  /// <summary><c>true</c> while System status is shown.</summary>
  public bool IsSystemStatusSelected => SelectedPage == SettingsPage.SystemStatus;

  /// <summary><c>true</c> while Search index is shown.</summary>
  public bool IsSearchIndexSelected => SelectedPage == SettingsPage.SearchIndex;

  /// <summary><c>true</c> while the area is shown to a caller with <c>system.health</c> (set by the shell).</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; }

  partial void OnIsShownChanged(bool value) => UpdateShown();

  /// <summary><c>true</c> when the caller has <c>system.maintain</c> (set by the shell).</summary>
  [ObservableProperty]
  public partial bool CanMaintain { get; set; }

  partial void OnCanMaintainChanged(bool value)
  {
    SystemHealth.CanMaintain = value;
    SearchIndex.CanMaintain = value;
  }

  /// <summary>Shows a page.</summary>
  [RelayCommand]
  public void Select(SettingsPage page) => SelectedPage = page;

  /// <summary>Stops both pages and forgets what they showed (sign-out, or the permission is gone).</summary>
  public void Clear()
  {
    IsShown = false;
    SystemHealth.Clear();
    SearchIndex.Clear();
    SelectedPage = SettingsPage.SystemStatus;
  }

  private void UpdateShown()
  {
    SystemHealth.IsShown = IsShown && IsSystemStatusSelected;
    SearchIndex.IsShown = IsShown && IsSearchIndexSelected;
  }

  private void OnNavigationRequested(object? sender, HealthNavigation where)
  {
    switch (where)
    {
      case HealthNavigation.SearchIndex:
        Select(SettingsPage.SearchIndex);
        break;
      case HealthNavigation.StartRebuild:
        Select(SettingsPage.SearchIndex);

        // The dialog needs the live index's settings: read them first. Never faults.
        _ = OpenRebuildDialogAsync();
        break;
      case HealthNavigation.FailedUploads:
        ProcessingRequested?.Invoke(this, UploadListFilter.Failed);
        break;
      case HealthNavigation.UploadsInProgress:
        ProcessingRequested?.Invoke(this, UploadListFilter.InProgress);
        break;
      case HealthNavigation.Services:
        ServicesRequested?.Invoke(this, EventArgs.Empty);
        break;
      default:
        break;
    }
  }

  private async Task OpenRebuildDialogAsync()
  {
    await SearchIndex.RefreshAsync();
    if (SearchIndex.OpenRebuildDialogCommand.CanExecute(null))
    {
      SearchIndex.OpenRebuildDialogCommand.Execute(null);
    }
  }
}