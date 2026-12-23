using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Settings → Access tags for an Access administrator (POC-5b slice 2): the list (shield chip, grants, who may add and
/// remove, documents, "Updating N" while the background re-apply runs), "Show archived", a side panel to create a tag or
/// change its name, colour, description, grants and delegation, archive, restore, or delete it while unused, and the
/// routing map (groups × Access tags). Saving a grant change on a used tag first shows how many documents it affects
/// and asks to confirm. Loads when the page is shown (<see cref="IsShown"/>).
/// </summary>
public sealed partial class AccessTagListViewModel : ObservableObject
{
  /// <summary>The side panel's message when the name is left blank.</summary>
  public const string NameRequiredMessage = "Enter a name.";

  /// <summary>The side panel's message when there is no grant.</summary>
  public const string GrantRequiredMessage = "Add at least one grant: pick a group and choose Grant.";

  /// <summary>The most grants a tag may have (the server's rule).</summary>
  public const int MaxGrants = 5;

  /// <summary>How many groups a search shows.</summary>
  public const int SearchLimit = 20;

  private const string DateFormat = "d MMM yyyy";

  private readonly IScriniumApiClient _apiClient;
  private readonly MetadataLists _lists;
  private readonly TimeProvider _timeProvider;
  private IReadOnlyList<AdminAccessTag> _entries = [];

  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public AccessTagListViewModel(IScriniumApiClient apiClient, MetadataLists lists, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(lists);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _lists = lists;
    _timeProvider = timeProvider;
    EditColor = TagPalette.All[0];
    EditGrants.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CanAddGrant));
    EditAdders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoAdders));
    EditRemovers.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoRemovers));
  }

  /// <summary>The palette's swatches.</summary>
  public IReadOnlyList<TagSwatch> Swatches { get; } = TagPalette.All;

  /// <summary>The rows shown: every active tag, and archived ones while <see cref="ShowArchived"/> is on.</summary>
  public ObservableCollection<AccessTagRow> Rows { get; } = new();

  /// <summary>The routing map's column names (active Access tags).</summary>
  public ObservableCollection<string> MapColumns { get; } = new();

  /// <summary>The routing map's rows (groups).</summary>
  public ObservableCollection<RoutingMapRow> MapRows { get; } = new();

  /// <summary>The grants in the side panel.</summary>
  public ObservableCollection<AccessTagGrantItem> EditGrants { get; } = new();

  /// <summary>The groups that may add the tag, in the side panel.</summary>
  public ObservableCollection<GroupRef> EditAdders { get; } = new();

  /// <summary>The groups that may remove the tag, in the side panel.</summary>
  public ObservableCollection<GroupRef> EditRemovers { get; } = new();

  /// <summary>The groups the last search found.</summary>
  public ObservableCollection<PrincipalSummary> GroupResults { get; } = new();

  /// <summary>The last load or the one running; for tests.</summary>
  public Task PendingLoad { get; private set; } = Task.CompletedTask;

  /// <summary>Whether archived tags are listed.</summary>
  [ObservableProperty]
  public partial bool ShowArchived { get; set; }

  partial void OnShowArchivedChanged(bool value) => RebuildRows();

  /// <summary><c>true</c> while the routing map is shown instead of the list.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsListShown))]
  public partial bool IsRoutingMapShown { get; private set; }

  /// <summary><c>true</c> while the list is shown.</summary>
  public bool IsListShown => !IsRoutingMapShown;

  /// <summary><c>true</c> while the page is shown (set by <see cref="SettingsViewModel"/>); showing it loads.</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; }

  partial void OnIsShownChanged(bool value)
  {
    if (value)
    {
      PendingLoad = LoadAsync();
    }
  }

  /// <summary><c>true</c> while the page loads.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsEmpty))]
  public partial bool IsLoading { get; private set; }

  /// <summary>Why the page couldn't be loaded, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError), nameof(IsEmpty))]
  public partial string? Error { get; private set; }

  /// <summary><c>true</c> when <see cref="Error"/> is set.</summary>
  public bool HasError => Error is not null;

  /// <summary><c>true</c> when the list loaded and has nothing to show.</summary>
  public bool IsEmpty => !IsLoading && Error is null && Rows.Count == 0;

  /// <summary><c>true</c> when the routing map has no group to show.</summary>
  public bool IsMapEmpty => MapRows.Count == 0;

  /// <summary><c>true</c> while the side panel is open.</summary>
  [ObservableProperty]
  public partial bool IsEditorOpen { get; private set; }

  /// <summary>The row the side panel edits, or <c>null</c> for a new tag.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(EditorTitle), nameof(IsEditingExisting), nameof(CanArchive), nameof(CanRestore), nameof(CanDelete), nameof(DeleteToolTip))]
  public partial AccessTagRow? Editing { get; private set; }

  /// <summary>"New Access tag" or "Edit Access tag".</summary>
  public string EditorTitle => Editing is null ? "New Access tag" : "Edit Access tag";

  /// <summary><c>true</c> when the side panel edits an existing tag.</summary>
  public bool IsEditingExisting => Editing is not null;

  /// <summary><c>true</c> when the edited tag can be archived.</summary>
  public bool CanArchive => Editing is { IsArchived: false };

  /// <summary><c>true</c> when the edited tag can be restored.</summary>
  public bool CanRestore => Editing is { IsArchived: true };

  /// <summary><c>true</c> when no document carries the edited tag.</summary>
  public bool CanDelete => Editing is { Entry.Documents: 0 };

  /// <summary>The Delete button's tooltip.</summary>
  public string DeleteToolTip => Editing is { Entry.Documents: > 0 } row
    ? string.Concat("Used by ", MetadataListRow.DocumentsCount(row.Entry.Documents), "; archive it instead")
    : "Delete this Access tag; no document carries it";

  /// <summary>The name in the side panel.</summary>
  [ObservableProperty]
  public partial string EditName { get; set; } = string.Empty;

  /// <summary>The description in the side panel.</summary>
  [ObservableProperty]
  public partial string EditDescription { get; set; } = string.Empty;

  /// <summary>The colour chosen in the side panel.</summary>
  [ObservableProperty]
  public partial TagSwatch EditColor { get; set; }

  /// <summary>The group search text in the side panel.</summary>
  [ObservableProperty]
  public partial string GroupSearchText { get; set; } = string.Empty;

  /// <summary><c>true</c> while fewer than <see cref="MaxGrants"/> grants are listed.</summary>
  public bool CanAddGrant => EditGrants.Count < MaxGrants;

  /// <summary><c>true</c> when nobody but people with Manage may add the tag.</summary>
  public bool HasNoAdders => EditAdders.Count == 0;

  /// <summary><c>true</c> when nobody but people with Manage may remove the tag.</summary>
  public bool HasNoRemovers => EditRemovers.Count == 0;

  /// <summary>Why the last save failed, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasEditorError))]
  public partial string? EditorError { get; private set; }

  /// <summary><c>true</c> when <see cref="EditorError"/> is set.</summary>
  public bool HasEditorError => EditorError is not null;

  /// <summary><c>true</c> while the impact confirmation is shown before a grant change is saved.</summary>
  [ObservableProperty]
  public partial bool IsConfirmingImpact { get; private set; }

  /// <summary>The impact confirmation's text, e.g. "Changing this affects 500 documents…".</summary>
  [ObservableProperty]
  public partial string ImpactText { get; private set; } = string.Empty;

  /// <summary><c>true</c> while a change is being saved.</summary>
  [ObservableProperty]
  public partial bool IsBusy { get; private set; }

  /// <summary>Returns the impact confirmation's text for <paramref name="documents"/> documents.</summary>
  public static string ImpactTextFor(int documents) =>
    string.Concat("Changing this affects ", MetadataListRow.DocumentsCount(documents), ". They are brought in line in the background.");

  /// <summary>Loads the list and the routing map.</summary>
  [RelayCommand]
  public async Task LoadAsync()
  {
    IsLoading = true;
    try
    {
      _entries = await _apiClient.GetAdminAccessTagsAsync();
      RoutingMap map = await _apiClient.GetRoutingMapAsync();
      BuildMap(map);
      Error = null;
    }
    catch (ScriniumApiException ex)
    {
      Error = ex.Message;
    }
    finally
    {
      IsLoading = false;
      RebuildRows();
    }
  }

  /// <summary>Shows the list.</summary>
  [RelayCommand]
  private void ShowList() => IsRoutingMapShown = false;

  /// <summary>Shows the routing map.</summary>
  [RelayCommand]
  private void ShowRoutingMap() => IsRoutingMapShown = true;

  /// <summary>Opens the side panel for a new tag.</summary>
  [RelayCommand]
  private void NewEntry()
  {
    Editing = null;
    EditName = string.Empty;
    EditDescription = string.Empty;
    EditColor = TagPickerViewModel.DefaultColor(_entries.Select(e => new TagSummary(e.Id, e.Name, e.Color, e.Description, e.Archived)));
    ResetPanel([], [], []);
  }

  /// <summary>Opens the side panel for a row.</summary>
  [RelayCommand]
  private void Edit(AccessTagRow? row)
  {
    if (row is null)
    {
      return;
    }

    Editing = row;
    EditName = row.Entry.Name;
    EditDescription = row.Entry.Description ?? string.Empty;
    EditColor = row.Swatch;
    ResetPanel(row.Entry.Grants, row.Entry.AddedBy, row.Entry.RemovedBy);
  }

  /// <summary>Closes the side panel without saving.</summary>
  [RelayCommand]
  private void CancelEdit()
  {
    IsEditorOpen = false;
    IsConfirmingImpact = false;
    Editing = null;
    EditorError = null;
  }

  /// <summary>Picks a swatch.</summary>
  [RelayCommand]
  private void ChooseColor(TagSwatch? swatch)
  {
    if (swatch is not null)
    {
      EditColor = swatch;
    }
  }

  /// <summary>Searches groups for <see cref="GroupSearchText"/>.</summary>
  [RelayCommand]
  private async Task SearchGroupsAsync()
  {
    try
    {
      IReadOnlyList<PrincipalSummary> found = await _apiClient.SearchGroupsAsync(GroupSearchText.Trim(), SearchLimit);
      GroupResults.Clear();
      foreach (PrincipalSummary group in found.Where(p => p.Kind == BundleAccessEntry.GroupKind))
      {
        GroupResults.Add(group);
      }

      EditorError = null;
    }
    catch (ScriniumApiException ex)
    {
      EditorError = ex.Message;
    }
  }

  /// <summary>Adds a grant for a found group (Write, without keep Read); a group already granted is left as it is.</summary>
  [RelayCommand]
  private void AddGrant(PrincipalSummary? group)
  {
    if (group is not null && CanAddGrant && EditGrants.All(g => g.GroupId != group.Id))
    {
      EditGrants.Add(new AccessTagGrantItem(group.Id, group.DisplayName, "write", false));
    }
  }

  /// <summary>Removes a grant from the side panel.</summary>
  [RelayCommand]
  private void RemoveGrant(AccessTagGrantItem? grant)
  {
    if (grant is not null)
    {
      EditGrants.Remove(grant);
    }
  }

  /// <summary>Lets a found group add the tag.</summary>
  [RelayCommand]
  private void AddAdder(PrincipalSummary? group) => AddGroup(EditAdders, group);

  /// <summary>Lets a found group remove the tag.</summary>
  [RelayCommand]
  private void AddRemover(PrincipalSummary? group) => AddGroup(EditRemovers, group);

  /// <summary>Takes a group off "Who may add".</summary>
  [RelayCommand]
  private void RemoveAdder(GroupRef? group)
  {
    if (group is not null)
    {
      EditAdders.Remove(group);
    }
  }

  /// <summary>Takes a group off "Who may remove".</summary>
  [RelayCommand]
  private void RemoveRemover(GroupRef? group)
  {
    if (group is not null)
    {
      EditRemovers.Remove(group);
    }
  }

  /// <summary>
  /// Creates the tag or saves the changes; the panel closes when it worked. A grant change on a tag documents carry
  /// first shows the impact confirmation instead.
  /// </summary>
  [RelayCommand]
  private async Task SaveAsync()
  {
    if (Validate() is { } error)
    {
      EditorError = error;
      return;
    }

    if (Editing is { } row && GrantsChanged(row.Entry))
    {
      int documents;
      try
      {
        documents = await _apiClient.GetAccessTagImpactAsync(row.Entry.Id);
      }
      catch (ScriniumApiException ex)
      {
        EditorError = ex.Message;
        return;
      }

      if (documents > 0)
      {
        ImpactText = ImpactTextFor(documents);
        IsConfirmingImpact = true;
        return;
      }
    }

    await SaveConfirmedAsync();
  }

  /// <summary>Saves after the impact confirmation.</summary>
  [RelayCommand]
  private async Task ConfirmImpactAsync()
  {
    IsConfirmingImpact = false;
    await SaveConfirmedAsync();
  }

  /// <summary>Closes the impact confirmation without saving; the panel keeps the changes.</summary>
  [RelayCommand]
  private void CancelImpact() => IsConfirmingImpact = false;

  /// <summary>Archives the edited tag.</summary>
  [RelayCommand]
  private async Task ArchiveAsync()
  {
    if (Editing is { } row)
    {
      await WriteAsync(async () => await _apiClient.ArchiveAccessTagAsync(row.Entry.Id));
    }
  }

  /// <summary>Restores the edited tag.</summary>
  [RelayCommand]
  private async Task RestoreAsync()
  {
    if (Editing is { } row)
    {
      await WriteAsync(async () => await _apiClient.RestoreAccessTagAsync(row.Entry.Id));
    }
  }

  /// <summary>Deletes the edited tag while no document carries it.</summary>
  [RelayCommand]
  private async Task DeleteAsync()
  {
    if (Editing is not { Entry.Documents: 0 } row)
    {
      return;
    }

    bool deleted = await WriteAsync(async () =>
    {
      await _apiClient.DeleteAccessTagAsync(row.Entry.Id);
      return null;
    });
    if (deleted)
    {
      CancelEdit();
    }
  }

  /// <summary>Forgets everything and closes the panel (sign-out, or the permission is gone).</summary>
  public void Clear()
  {
    IsShown = false;
    _entries = [];
    Error = null;
    ShowArchived = false;
    IsRoutingMapShown = false;
    MapColumns.Clear();
    MapRows.Clear();
    CancelEdit();
    RebuildRows();
  }

  private static void AddGroup(ObservableCollection<GroupRef> groups, PrincipalSummary? group)
  {
    if (group is not null && groups.All(g => g.Id != group.Id))
    {
      groups.Add(new GroupRef(group.Id, group.DisplayName));
    }
  }

  private string? Validate()
  {
    if (EditName.Trim().Length == 0)
    {
      return NameRequiredMessage;
    }

    return EditGrants.Count == 0 ? GrantRequiredMessage : null;
  }

  private bool GrantsChanged(AdminAccessTag entry) =>
    !entry.Grants.Select(g => (g.GroupId, g.Level, g.KeepReadAfterHandOff)).OrderBy(g => g.GroupId)
      .SequenceEqual(GrantChanges().Select(g => (g.GroupId, g.Level, g.KeepReadAfterHandOff)).OrderBy(g => g.GroupId));

  private List<AccessTagGrantChange> GrantChanges() => EditGrants.Select(g => new AccessTagGrantChange(g.GroupId, g.LevelName, g.KeepReadAfterHandOff)).ToList();

  private async Task SaveConfirmedAsync()
  {
    string name = EditName.Trim();
    string description = EditDescription.Trim();
    List<AccessTagGrantChange> grants = GrantChanges();
    List<Guid> adders = EditAdders.Select(g => g.Id).ToList();
    List<Guid> removers = EditRemovers.Select(g => g.Id).ToList();
    AccessTagRow? editing = Editing;
    bool saved = await WriteAsync(async () =>
    {
      if (editing is null)
      {
        return await _apiClient.CreateAccessTagAsync(new AccessTagCreate(name, EditColor.Name, description, grants, adders, removers));
      }

      AdminAccessTag entry = editing.Entry;
      AdminAccessTag result = entry;
      if (name != entry.Name || EditColor.Name != entry.Color || description != (entry.Description ?? string.Empty))
      {
        result = await _apiClient.ChangeAccessTagAsync(entry.Id, new ListEntryChange(name, EditColor.Name, description));
      }

      if (GrantsChanged(entry))
      {
        result = await _apiClient.ReplaceAccessTagGrantsAsync(entry.Id, grants);
      }

      if (!entry.AddedBy.Select(g => g.Id).Order().SequenceEqual(adders.Order()) || !entry.RemovedBy.Select(g => g.Id).Order().SequenceEqual(removers.Order()))
      {
        result = await _apiClient.ReplaceAccessTagDelegatesAsync(entry.Id, adders, removers);
      }

      return result;
    });
    if (saved)
    {
      CancelEdit();
    }
  }

  private void ResetPanel(IEnumerable<AccessTagGrant> grants, IEnumerable<GroupRef> adders, IEnumerable<GroupRef> removers)
  {
    EditGrants.Clear();
    foreach (AccessTagGrant grant in grants)
    {
      EditGrants.Add(new AccessTagGrantItem(grant.GroupId, grant.GroupName, grant.Level, grant.KeepReadAfterHandOff));
    }

    EditAdders.Clear();
    foreach (GroupRef group in adders)
    {
      EditAdders.Add(group);
    }

    EditRemovers.Clear();
    foreach (GroupRef group in removers)
    {
      EditRemovers.Add(group);
    }

    GroupSearchText = string.Empty;
    GroupResults.Clear();
    EditorError = null;
    IsConfirmingImpact = false;
    IsEditorOpen = true;
  }

  // Runs a write, then reloads this page and the shared lists. A write that answers a tag keeps the panel on it.
  private async Task<bool> WriteAsync(Func<Task<AdminAccessTag?>> write)
  {
    IsBusy = true;
    EditorError = null;
    try
    {
      AdminAccessTag? changed = await write();
      await LoadAsync();
      if (changed is not null && IsEditorOpen && Editing is not null)
      {
        Editing = ToRow(changed);
      }

      await _lists.LoadAsync();
      return true;
    }
    catch (ScriniumApiException ex)
    {
      EditorError = ex.Message;
      return false;
    }
    finally
    {
      IsBusy = false;
    }
  }

  private void BuildMap(RoutingMap map)
  {
    MapColumns.Clear();
    MapRows.Clear();
    foreach (TagSummary tag in map.Tags)
    {
      MapColumns.Add(tag.Name);
    }

    Dictionary<(Guid, Guid), RoutingMapCell> cells = map.Cells.ToDictionary(c => (c.GroupId, c.TagId));
    foreach (GroupRef group in map.Groups)
    {
      List<RoutingMapCellItem> row = map.Tags
        .Select(t => cells.TryGetValue((group.Id, t.Id), out RoutingMapCell? c)
          ? new RoutingMapCellItem(t.Name, c.Adds, c.Removes, c.Gets is null ? null : AccessTagRow.LevelText(c.Gets), c.KeepsRead)
          : new RoutingMapCellItem(t.Name, false, false, null, false))
        .ToList();
      MapRows.Add(new RoutingMapRow(group.Name, row));
    }

    OnPropertyChanged(nameof(IsMapEmpty));
  }

  private void RebuildRows()
  {
    Rows.Clear();
    foreach (AdminAccessTag entry in _entries.Where(e => ShowArchived || !e.Archived).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
    {
      Rows.Add(ToRow(entry));
    }

    OnPropertyChanged(nameof(IsEmpty));
  }

  private AccessTagRow ToRow(AdminAccessTag entry)
  {
    string date = TimeZoneInfo.ConvertTime(entry.CreatedAt, _timeProvider.LocalTimeZone).ToString(DateFormat, CultureInfo.InvariantCulture);
    string created = entry.CreatedBy is null ? date : string.Concat(entry.CreatedBy, " · ", date);
    return new AccessTagRow(entry, TagPalette.Find(entry.Color) ?? TagPalette.All[0], created);
  }
}
