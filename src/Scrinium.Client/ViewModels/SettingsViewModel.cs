using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Health;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The Settings area (ADMIN-1, the rail's Admin): a left navigation with System status and Search index (for
/// <c>system.health</c>), Tags, Document types and Statuses (for <c>metadata.manage</c>, POC-5, WORK-1) and Access tags (for
/// <c>access-tags.manage</c>, POC-5b) built and the rest planned
/// (UI-22). Each page is enabled for its own permission. Only the selected page loads or polls, and only while the area
/// is shown (<see cref="IsShown"/>).
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
  public SettingsViewModel(SystemHealthViewModel systemHealth, SearchIndexViewModel searchIndex, TagListViewModel tags, DocumentTypeListViewModel documentTypes, AccessTagListViewModel accessTags, StatusListViewModel statuses)
  {
    ArgumentNullException.ThrowIfNull(systemHealth);
    ArgumentNullException.ThrowIfNull(searchIndex);
    ArgumentNullException.ThrowIfNull(tags);
    ArgumentNullException.ThrowIfNull(documentTypes);
    ArgumentNullException.ThrowIfNull(accessTags);
    ArgumentNullException.ThrowIfNull(statuses);
    SystemHealth = systemHealth;
    SearchIndex = searchIndex;
    Tags = tags;
    DocumentTypes = documentTypes;
    AccessTags = accessTags;
    Statuses = statuses;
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

  /// <summary>The Tags page (POC-5).</summary>
  public TagListViewModel Tags { get; }

  /// <summary>The Document types page (POC-5).</summary>
  public DocumentTypeListViewModel DocumentTypes { get; }

  /// <summary>The Statuses page (WORK-1).</summary>
  public StatusListViewModel Statuses { get; }

  /// <summary>The Access tags page (POC-5b).</summary>
  public AccessTagListViewModel AccessTags { get; }

  /// <summary>The page shown.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsSystemStatusSelected), nameof(IsSearchIndexSelected), nameof(IsTagsSelected), nameof(IsDocumentTypesSelected), nameof(IsAccessTagsSelected), nameof(IsStatusesSelected))]
  public partial SettingsPage SelectedPage { get; private set; }

  partial void OnSelectedPageChanged(SettingsPage value) => UpdateShown();

  /// <summary><c>true</c> while System status is shown.</summary>
  public bool IsSystemStatusSelected => SelectedPage == SettingsPage.SystemStatus;

  /// <summary><c>true</c> while Search index is shown.</summary>
  public bool IsSearchIndexSelected => SelectedPage == SettingsPage.SearchIndex;

  /// <summary><c>true</c> while Tags is shown.</summary>
  public bool IsTagsSelected => SelectedPage == SettingsPage.Tags;

  /// <summary><c>true</c> while Document types is shown.</summary>
  public bool IsDocumentTypesSelected => SelectedPage == SettingsPage.DocumentTypes;

  /// <summary><c>true</c> while Statuses is shown.</summary>
  public bool IsStatusesSelected => SelectedPage == SettingsPage.Statuses;

  /// <summary><c>true</c> while Access tags is shown.</summary>
  public bool IsAccessTagsSelected => SelectedPage == SettingsPage.AccessTags;

  /// <summary><c>true</c> when the caller has <c>system.health</c>: System status and Search index are enabled (set by the shell).</summary>
  [ObservableProperty]
  public partial bool CanViewSystem { get; set; }

  partial void OnCanViewSystemChanged(bool value) => SelectAllowedPage();

  /// <summary><c>true</c> when the caller has <c>metadata.manage</c>: Tags, Document types and Statuses are enabled (set by the shell).</summary>
  [ObservableProperty]
  public partial bool CanManageMetadata { get; set; }

  partial void OnCanManageMetadataChanged(bool value) => SelectAllowedPage();

  /// <summary><c>true</c> when the caller has <c>access-tags.manage</c>: Access tags is enabled (set by the shell).</summary>
  [ObservableProperty]
  public partial bool CanManageAccessTags { get; set; }

  partial void OnCanManageAccessTagsChanged(bool value) => SelectAllowedPage();

  /// <summary>The tooltip of System status and Search index while the caller lacks <c>system.health</c>.</summary>
  public const string NeedsSystemHealth = "Needs the System administrator role.";

  /// <summary>The tooltip of Tags and Document types while the caller lacks <c>metadata.manage</c>.</summary>
  public const string NeedsMetadataManage = "Needs the Records manager role.";

  /// <summary>The tooltip of Access tags while the caller lacks <c>access-tags.manage</c>.</summary>
  public const string NeedsAccessTagsManage = "Needs the Access administrator role.";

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

  /// <summary>Shows a page the caller may use; a page they may not use is ignored.</summary>
  [RelayCommand]
  public void Select(SettingsPage page)
  {
    if (IsAllowed(page))
    {
      SelectedPage = page;
    }
  }

  /// <summary>Returns <c>true</c> when the caller's permissions enable <paramref name="page"/>.</summary>
  public bool IsAllowed(SettingsPage page) => page switch
  {
    SettingsPage.SystemStatus or SettingsPage.SearchIndex => CanViewSystem,
    SettingsPage.Tags or SettingsPage.DocumentTypes or SettingsPage.Statuses => CanManageMetadata,
    SettingsPage.AccessTags => CanManageAccessTags,
    _ => false,
  };

  /// <summary>Stops both pages and forgets what they showed (sign-out, or the permission is gone).</summary>
  public void Clear()
  {
    IsShown = false;
    SystemHealth.Clear();
    SearchIndex.Clear();
    Tags.Clear();
    DocumentTypes.Clear();
    Statuses.Clear();
    AccessTags.Clear();
    CanViewSystem = false;
    CanManageMetadata = false;
    CanManageAccessTags = false;
    SelectedPage = SettingsPage.SystemStatus;
  }

  // Keeps the selection on a page the caller may use: System status first, else Tags, else Access tags.
  private void SelectAllowedPage()
  {
    if (!IsAllowed(SelectedPage))
    {
      SelectedPage = CanViewSystem ? SettingsPage.SystemStatus
        : CanManageMetadata ? SettingsPage.Tags
        : CanManageAccessTags ? SettingsPage.AccessTags
        : SettingsPage.SystemStatus;
    }

    UpdateShown();
  }

  private void UpdateShown()
  {
    bool shown = IsShown && IsAllowed(SelectedPage);
    SystemHealth.IsShown = shown && IsSystemStatusSelected;
    SearchIndex.IsShown = shown && IsSearchIndexSelected;
    Tags.IsShown = shown && IsTagsSelected;
    DocumentTypes.IsShown = shown && IsDocumentTypesSelected;
    Statuses.IsShown = shown && IsStatusesSelected;
    AccessTags.IsShown = shown && IsAccessTagsSelected;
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