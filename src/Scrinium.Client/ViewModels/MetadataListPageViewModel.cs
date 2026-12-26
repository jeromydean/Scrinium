using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// A Settings page that keeps one managed list (POC-5 slice 6): the list with use counts and creators, "Show archived",
/// and a side panel to create an entry, change its name, colour (tags only) and description, archive, restore, or
/// delete it while no document uses it. After every change the shared <see cref="MetadataLists"/> reloads, so the
/// pickers and the filter panel show it at once. Loads when the page is shown (<see cref="IsShown"/>); nothing polls.
/// </summary>
public abstract partial class MetadataListPageViewModel : ObservableObject
{
  /// <summary>The side panel's message when the name is left blank.</summary>
  public const string NameRequiredMessage = "Enter a name.";

  private const string DateFormat = "d MMM yyyy";

  private readonly IScriniumApiClient _apiClient;
  private readonly MetadataLists _lists;
  private readonly TimeProvider _timeProvider;
  private IReadOnlyList<AdminListEntry> _entries = [];

  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  protected MetadataListPageViewModel(IScriniumApiClient apiClient, MetadataLists lists, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(lists);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _lists = lists;
    _timeProvider = timeProvider;
    EditColor = TagPalette.All[0];
  }

  /// <summary>The app's shared lists, reloaded after every change.</summary>
  protected MetadataLists Lists => _lists;

  /// <summary>Which list the page keeps.</summary>
  public abstract MetadataListKind Kind { get; }

  /// <summary>The entry's noun in lower case, e.g. "tag".</summary>
  public abstract string Noun { get; }

  /// <summary>The entries' noun in lower case, e.g. "tags".</summary>
  protected virtual string NounPlural => Noun + "s";

  /// <summary><c>true</c> when entries have a colour (tags).</summary>
  public bool HasColor => Kind == MetadataListKind.Tags;

  /// <summary>The new entry button's text, e.g. "New tag".</summary>
  public string NewEntryText => "New " + Noun;

  /// <summary>The text shown while the list has no entry to show.</summary>
  public string EmptyText => string.Format(CultureInfo.InvariantCulture, "No {0} yet. Choose {1} to add one.", NounPlural, NewEntryText);

  /// <summary>The palette's swatches for a tag's colour.</summary>
  public IReadOnlyList<TagSwatch> Swatches { get; } = TagPalette.All;

  /// <summary>The rows shown: every active entry, and archived ones while <see cref="ShowArchived"/> is on.</summary>
  public ObservableCollection<MetadataListRow> Rows { get; } = new();

  /// <summary>The last load or the one running; for tests.</summary>
  public Task PendingLoad { get; private set; } = Task.CompletedTask;

  /// <summary>Whether archived entries are listed (off by default).</summary>
  [ObservableProperty]
  public partial bool ShowArchived { get; set; }

  partial void OnShowArchivedChanged(bool value) => RebuildRows();

  /// <summary><c>true</c> while the page is shown (set by <see cref="SettingsViewModel"/>); showing it loads the list.</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; }

  partial void OnIsShownChanged(bool value)
  {
    if (value)
    {
      PendingLoad = LoadAsync();
    }
  }

  /// <summary><c>true</c> while the list loads.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsEmpty))]
  public partial bool IsLoading { get; private set; }

  /// <summary>Why the list couldn't be loaded, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError), nameof(IsEmpty))]
  public partial string? Error { get; private set; }

  /// <summary><c>true</c> when <see cref="Error"/> is set.</summary>
  public bool HasError => Error is not null;

  /// <summary><c>true</c> when the list loaded and has nothing to show.</summary>
  public bool IsEmpty => !IsLoading && Error is null && Rows.Count == 0;

  /// <summary><c>true</c> while the side panel is open.</summary>
  [ObservableProperty]
  public partial bool IsEditorOpen { get; private set; }

  /// <summary>The row the side panel edits, or <c>null</c> for a new entry.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(EditorTitle), nameof(IsEditingExisting), nameof(CanArchive), nameof(CanRestore), nameof(CanDelete), nameof(DeleteToolTip))]
  public partial MetadataListRow? Editing { get; private set; }

  /// <summary>The side panel's heading, e.g. "New tag" or "Edit tag".</summary>
  public string EditorTitle => Editing is null ? NewEntryText : "Edit " + Noun;

  /// <summary><c>true</c> when the side panel edits an existing entry (Archive, Restore and Delete show).</summary>
  public bool IsEditingExisting => Editing is not null;

  /// <summary><c>true</c> when the edited entry is active and can be archived.</summary>
  public bool CanArchive => Editing is { IsArchived: false };

  /// <summary><c>true</c> when the edited entry is archived and can be restored.</summary>
  public bool CanRestore => Editing is { IsArchived: true };

  /// <summary><c>true</c> when no document uses the edited entry, so it can be deleted.</summary>
  public bool CanDelete => Editing is { Entry: { Documents: 0, DocumentTypes: 0 } };

  /// <summary>The Delete button's tooltip: why it is disabled while documents use the entry.</summary>
  public string DeleteToolTip => Editing is { } row && !CanDelete
    ? string.Concat("Used by ", row.UsedByText, "; archive it instead")
    : string.Concat("Delete this ", Noun, "; no document uses it");

  /// <summary>The name in the side panel.</summary>
  [ObservableProperty]
  public partial string EditName { get; set; } = string.Empty;

  /// <summary>The description in the side panel.</summary>
  [ObservableProperty]
  public partial string EditDescription { get; set; } = string.Empty;

  /// <summary>The colour chosen in the side panel (tags).</summary>
  [ObservableProperty]
  public partial TagSwatch EditColor { get; set; }

  /// <summary>Why the last save in the side panel failed, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasEditorError))]
  public partial string? EditorError { get; private set; }

  /// <summary><c>true</c> when <see cref="EditorError"/> is set.</summary>
  public bool HasEditorError => EditorError is not null;

  /// <summary><c>true</c> while a change is being saved.</summary>
  [ObservableProperty]
  public partial bool IsBusy { get; private set; }

  /// <summary>Loads the list from the server.</summary>
  [RelayCommand]
  public async Task LoadAsync()
  {
    IsLoading = true;
    try
    {
      _entries = await _apiClient.GetAdminListAsync(Kind);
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

  /// <summary>Opens the side panel for a new entry, with the least used colour chosen.</summary>
  [RelayCommand]
  private void NewEntry()
  {
    Editing = null;
    EditName = string.Empty;
    EditDescription = string.Empty;
    EditColor = TagPickerViewModel.DefaultColor(_entries.Select(e => new TagSummary(e.Id, e.Name, e.Color ?? string.Empty, e.Description, e.Archived)));
    EditorError = null;
    OnEditorOpening(null);
    IsEditorOpen = true;
  }

  /// <summary>Fills the parts of the side panel that only this list has.</summary>
  /// <param name="entry">The entry to edit, or <c>null</c> for a new one.</param>
  protected virtual void OnEditorOpening(AdminListEntry? entry)
  {
  }

  /// <summary>Adds the parts of the side panel that only this list has to what is saved.</summary>
  protected virtual ListEntryChange Complete(ListEntryChange change) => change;

  /// <summary>Returns the entries in the order shown.</summary>
  protected virtual IEnumerable<AdminListEntry> Sort(IEnumerable<AdminListEntry> entries) =>
    entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);

  /// <summary>Opens the side panel for a row.</summary>
  [RelayCommand]
  private void Edit(MetadataListRow? row)
  {
    if (row is null)
    {
      return;
    }

    Editing = row;
    EditName = row.Entry.Name;
    EditDescription = row.Entry.Description ?? string.Empty;
    EditColor = row.Swatch ?? TagPalette.All[0];
    EditorError = null;
    OnEditorOpening(row.Entry);
    IsEditorOpen = true;
  }

  /// <summary>Closes the side panel without saving.</summary>
  [RelayCommand]
  private void CancelEdit()
  {
    IsEditorOpen = false;
    Editing = null;
    EditorError = null;
  }

  /// <summary>Picks a swatch for the entry (tags).</summary>
  [RelayCommand]
  private void ChooseColor(TagSwatch? swatch)
  {
    if (swatch is not null)
    {
      EditColor = swatch;
    }
  }

  /// <summary>Creates the entry or saves the changes; the panel closes when it worked.</summary>
  [RelayCommand]
  private async Task SaveAsync()
  {
    string name = EditName.Trim();
    if (name.Length == 0)
    {
      EditorError = NameRequiredMessage;
      return;
    }

    ListEntryChange change = Complete(new ListEntryChange(name, HasColor ? EditColor.Name : null, EditDescription.Trim()));
    MetadataListRow? editing = Editing;
    bool saved = await WriteAsync(async () => editing is null
      ? await _apiClient.CreateAdminListEntryAsync(Kind, change)
      : await _apiClient.ChangeAdminListEntryAsync(Kind, editing.Entry.Id, change));
    if (saved)
    {
      CancelEdit();
    }
  }

  /// <summary>Archives the edited entry; the panel stays open to offer Restore.</summary>
  [RelayCommand]
  private async Task ArchiveAsync()
  {
    if (Editing is { } row)
    {
      await WriteAsync(async () => await _apiClient.ArchiveAdminListEntryAsync(Kind, row.Entry.Id));
    }
  }

  /// <summary>Restores the edited entry; the panel stays open.</summary>
  [RelayCommand]
  private async Task RestoreAsync()
  {
    if (Editing is { } row)
    {
      await WriteAsync(async () => await _apiClient.RestoreAdminListEntryAsync(Kind, row.Entry.Id));
    }
  }

  /// <summary>Deletes the edited entry while no document uses it; the panel closes when it worked.</summary>
  [RelayCommand]
  private async Task DeleteAsync()
  {
    if (!CanDelete || Editing is not { } row)
    {
      return;
    }

    bool deleted = await WriteAsync(async () =>
    {
      await _apiClient.DeleteAdminListEntryAsync(Kind, row.Entry.Id);
      return null;
    });
    if (deleted)
    {
      CancelEdit();
    }
  }

  /// <summary>Forgets the list and closes the panel (sign-out, or the permission is gone).</summary>
  public void Clear()
  {
    IsShown = false;
    _entries = [];
    Error = null;
    ShowArchived = false;
    CancelEdit();
    RebuildRows();
  }

  // Runs a write, then reloads this list and the shared lists. A write that answers an entry keeps the panel on it.
  private async Task<bool> WriteAsync(Func<Task<AdminListEntry?>> write)
  {
    IsBusy = true;
    EditorError = null;
    try
    {
      AdminListEntry? changed = await write();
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

  private void RebuildRows()
  {
    Rows.Clear();
    foreach (AdminListEntry entry in Sort(_entries.Where(e => ShowArchived || !e.Archived)))
    {
      Rows.Add(ToRow(entry));
    }

    OnPropertyChanged(nameof(IsEmpty));
  }

  private MetadataListRow ToRow(AdminListEntry entry)
  {
    string date = TimeZoneInfo.ConvertTime(entry.CreatedAt, _timeProvider.LocalTimeZone).ToString(DateFormat, CultureInfo.InvariantCulture);
    string created = entry.CreatedBy is null ? date : string.Concat(entry.CreatedBy, " · ", date);
    return new MetadataListRow(entry, HasColor ? TagPalette.Find(entry.Color) : null, created);
  }
}