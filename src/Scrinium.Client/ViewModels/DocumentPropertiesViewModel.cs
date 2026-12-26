using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The inspector's editable properties of one document (POC-5): the title, the document type and the tags. Each
/// field saves on its own. Title and type are saved against the version last loaded (optimistic concurrency): when
/// someone else changed the <em>other</em> field the save goes through once more silently and a note says so; when
/// they changed the <em>same</em> field a notice names who changed it to what, with Use mine and Keep theirs. A lost
/// document or lost access makes the fields read-only; a network or server error keeps the user's value and offers
/// Retry. Every save shows "Saved · Undo" for <see cref="SavedNoticeDuration"/>. Nothing polls: the values are
/// reloaded when the document is activated (<see cref="ReloadAsync"/>) and when an edit starts. WORK-1: the status, the assignee
/// and the three dates save the same way (DocumentPropertiesViewModel.Work.cs).
/// </summary>
public sealed partial class DocumentPropertiesViewModel : ObservableObject, IDisposable
{
  /// <summary>Why a person with Read only can't change anything.</summary>
  public const string ReadOnlyReason = "You can view this document but not change it";

  /// <summary>Shown when the document is gone or access was lost.</summary>
  public const string LostAccessMessage = "You can no longer change this document.";

  /// <summary>The type picker's tooltip while there are no types.</summary>
  public const string NoTypesReason = "No document types yet; a Records manager adds them in Settings → Document types";

  /// <summary>"+ Add"'s tooltip while there are no tags.</summary>
  public const string NoTagsReason = "No tags yet; a Records manager adds them in Settings → Tags";

  /// <summary>"+ Add"'s tooltip when every tag is on the document.</summary>
  public const string AllAppliedReason = "Every tag is already on this document";

  /// <summary>How long "Saved · Undo" shows.</summary>
  public static readonly TimeSpan SavedNoticeDuration = TimeSpan.FromSeconds(5);

  private readonly IScriniumApiClient _apiClient;
  private readonly TimeProvider _timeProvider;
  private readonly TimeZoneInfo _zone;
  private readonly CancellationTokenSource _cancellation = new();
  private BundleProperties? _base;
  private string? _fileTitle;
  private string? _firstFileName;
  private long _documentNumber;
  private List<DocumentTypeSummary> _types = [];
  private List<TagSummary> _addable = [];
  private bool _canCreateTag;
  private Dictionary<Guid, IReadOnlyList<AccessTagGrant>>? _accessGrants;
  private Func<Task>? _undo;
  private Func<Task>? _retry;
  private CancellationTokenSource? _savedNoticeTimer;
  private PendingConflict? _conflict;
  private bool _disposed;

  // T opened the tag picker (UI-31): it stays open for more tags.
  private bool _addsSeveralTags;

  // How many saves and questions to the server about a change are on their way.
  private int _pendingChanges;

  /// <summary>Creates the properties of one document, empty until <see cref="Load"/>.</summary>
  /// <param name="apiClient">The API client.</param>
  /// <param name="bundleId">The document.</param>
  /// <param name="timeProvider">The clock of the "Saved · Undo" notice.</param>
  /// <param name="zone">The time zone times are shown in.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DocumentPropertiesViewModel(IScriniumApiClient apiClient, Guid bundleId, TimeProvider timeProvider, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(zone);
    _apiClient = apiClient;
    _timeProvider = timeProvider;
    _zone = zone;
    BundleId = bundleId;
    AssigneePicker = new AssigneePickerViewModel((query, ct) => apiClient.SearchAssigneesAsync(bundleId, query, AssigneePickerViewModel.Limit, ct), AssignAsync, timeProvider);
    Days =
    [
      new DocumentDayItem(PropertyField.DocumentDate, "Document date", SaveDayAsync),
      new DocumentDayItem(PropertyField.DueDate, "Due date", SaveDayAsync),
      new DocumentDayItem(PropertyField.ExpiresDate, "Expiry date", SaveDayAsync),
    ];
    TagPicker = new TagPickerViewModel(apiClient, tag => AddTagCommand.ExecuteAsync(tag), OnTagCreatedAsync, CommitEmptyTagAsync);
  }

  /// <summary>Raised after the user created a tag from "+ Add" (decision 11): the app's tag lists should reload.</summary>
  public event EventHandler? TagCreated;

  /// <summary>Raised after a save with the values now stored (WORK-1): the search's rows and filters follow.</summary>
  public event EventHandler<BundleProperties>? PropertiesSaved;

  /// <summary>Raised when the stored title changed (a save, a reload); the inspector's header and the tab follow.</summary>
  public event EventHandler? TitleChanged;

  /// <summary>Raised when a tag chip (not its ✕) is clicked: Search should open filtered by the tag.</summary>
  public event EventHandler<TagChipItem>? TagFilterRequested;

  /// <summary>Raised after adding or removing an Access tag changed who may see the document (POC-5b): the access section reloads.</summary>
  public event EventHandler? AccessChanged;

  /// <summary>
  /// Raised when the user removed an Access tag and can no longer see the document (POC-5b, choice 9): its tab
  /// closes and the status bar says so.
  /// </summary>
  public event EventHandler? HandedOn;

  /// <summary>The "what changes" notice shown before an Access tag is added or removed (POC-5b).</summary>
  public AccessTagNoticeViewModel Notice { get; } = new();

  /// <summary>The document.</summary>
  public Guid BundleId { get; }

  /// <summary><c>true</c> once the values were loaded.</summary>
  [ObservableProperty]
  public partial bool IsLoaded { get; private set; }

  /// <summary>The title a person set, or <c>null</c>.</summary>
  public string? StoredTitle => _base?.Title;

  /// <summary>The title shown: the stored title, else the fallback (<see cref="DocumentTitle.ForResult"/>).</summary>
  public string DisplayTitle => DocumentTitle.ForResult(StoredTitle, _fileTitle, _documentNumber, _firstFileName);

  /// <summary>The title box's placeholder: the fallback title shown while no title is set.</summary>
  public string TitlePlaceholder => DocumentTitle.ForResult(null, _fileTitle, _documentNumber, _firstFileName);

  /// <summary>Whether the user has Write (from the server).</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CanChange), nameof(EditDisabledReason), nameof(IsTypePickerEnabled), nameof(TypePickerTooltip), nameof(CanAddTag), nameof(AddTagTooltip), nameof(EditTitleTooltip), nameof(StatusPickerTooltip), nameof(AssigneePickerTooltip), nameof(CanAddRow))]
  public partial bool CanEdit { get; private set; }

  /// <summary><c>true</c> after the document went away or access was lost: everything is read-only.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CanChange), nameof(CanChangeTags), nameof(EditDisabledReason), nameof(IsTypePickerEnabled), nameof(TypePickerTooltip), nameof(CanAddTag), nameof(AddTagTooltip), nameof(EditTitleTooltip), nameof(StatusPickerTooltip), nameof(AssigneePickerTooltip), nameof(CanAddRow))]
  public partial bool IsLocked { get; private set; }

  /// <summary><c>true</c> while the user may change the fields.</summary>
  public bool CanChange => CanEdit && !IsLocked;

  /// <summary>
  /// Whether a tag chip's ✕ may be used: the server decides per tag (<see cref="PropertyTagItem.CanRemove"/>), since
  /// an Access tag's delegation lets people with Read remove it (POC-5b).
  /// </summary>
  public bool CanChangeTags => !IsLocked;

  /// <summary>The pencil's tooltip when it's disabled, or <c>null</c>.</summary>
  public string? EditDisabledReason => IsLocked ? LostAccessMessage : CanEdit ? null : ReadOnlyReason;

  /// <summary>The pencil's tooltip: why it's disabled, or what it does.</summary>
  public string EditTitleTooltip => EditDisabledReason ?? "Edit the title (F2)";

  /// <summary><c>true</c> while the title is a text box.</summary>
  [ObservableProperty]
  public partial bool IsEditingTitle { get; private set; }

  /// <summary>The title box's text.</summary>
  [ObservableProperty]
  public partial string TitleText { get; set; } = string.Empty;

  /// <summary>"Last changed by Alex Morgan, 23 Dec 2026 14:05", or <c>null</c> when nobody changed the title or type yet.</summary>
  [ObservableProperty]
  public partial string? LastChangedText { get; private set; }

  /// <summary>The type shown: its name, "Contract (archived)", or "No type".</summary>
  [ObservableProperty]
  public partial string DocumentTypeText { get; private set; } = DocumentTypeChoice.None.Name;

  /// <summary>The document's type as a filter of the search (UI-46); <c>null</c> without a type.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasTypeLink))]
  public partial FilterLink? TypeLink { get; private set; }

  /// <summary><c>true</c> when the document has a type to filter by.</summary>
  public bool HasTypeLink => TypeLink is not null;

  /// <summary>The type picker's entries matching <see cref="TypeFilterText"/>: "No type", then the active types.</summary>
  public ObservableCollection<DocumentTypeChoice> TypeChoices { get; } = [];

  /// <summary>The type picker's search text.</summary>
  [ObservableProperty]
  public partial string TypeFilterText { get; set; } = string.Empty;

  /// <summary><c>true</c> while the type picker is open.</summary>
  [ObservableProperty]
  public partial bool IsTypePickerOpen { get; set; }

  /// <summary><c>true</c> when at least one active type exists (from the last load of the list).</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsTypePickerEnabled), nameof(TypePickerTooltip))]
  public partial bool HasDocumentTypes { get; private set; } = true;

  /// <summary>Whether the type picker can open.</summary>
  public bool IsTypePickerEnabled => CanChange && HasDocumentTypes;

  /// <summary>The type picker's tooltip: why it's disabled, or what it does.</summary>
  public string TypePickerTooltip => EditDisabledReason ?? (HasDocumentTypes ? "Choose the document type (Y)" : NoTypesReason);

  /// <summary>The document's tags, by name.</summary>
  public ObservableCollection<PropertyTagItem> Tags { get; } = [];

  /// <summary><c>true</c> when the document has tags.</summary>
  public bool HasTags => Tags.Count > 0;

  /// <summary>"+ Add"'s list: the tags the user may add, matching what they type, and Create "…" (decision 11).</summary>
  public TagPickerViewModel TagPicker { get; }

  /// <summary><c>true</c> while the "+ Add" list is open.</summary>
  [ObservableProperty]
  public partial bool IsTagPickerOpen { get; set; }

  /// <summary>Why no tag can be added (<see cref="AddableTags.NoTags"/> and the others), or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CanAddTag), nameof(AddTagTooltip))]
  public partial string? AddableReason { get; private set; }

  /// <summary>
  /// Whether "+ Add" is enabled: something to add, or nothing to add (no tags yet, or every tag already on the
  /// document) but the user may create one (decision 11).
  /// </summary>
  /// <remarks>People with Read only may still add an Access tag delegated to them (POC-5b), when the server offers one.</remarks>
  public bool CanAddTag => !IsLocked && (CanEdit || _addable.Count > 0) && (AddableReason is null || (_canCreateTag && AddableReason is Api.AddableTags.NoTags or Api.AddableTags.AllApplied));

  /// <summary>"+ Add"'s tooltip: why it's disabled, or what it does.</summary>
  public string AddTagTooltip => IsLocked ? LostAccessMessage : AddableReason switch
  {
    Api.AddableTags.NoTags when !_canCreateTag => NoTagsReason,
    Api.AddableTags.NotAllowed => ReadOnlyReason,
    Api.AddableTags.AllApplied when !_canCreateTag => AllAppliedReason,
    _ => CanEdit || _addable.Count > 0 ? "Add a tag (T)" : ReadOnlyReason,
  };

  /// <summary>Whether "Saved · Undo" offers Undo: not after removing an Access tag the user may not add back (POC-5b).</summary>
  [ObservableProperty]
  public partial bool CanUndo { get; private set; }

  /// <summary>The field whose "Saved · Undo" shows, or <see cref="PropertyField.None"/>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsTitleSaved), nameof(IsTypeSaved), nameof(IsTagsSaved), nameof(IsStatusSaved), nameof(IsAssigneeSaved))]
  public partial PropertyField SavedField { get; private set; }

  /// <summary>"Saved · Undo" beside the title.</summary>
  public bool IsTitleSaved => SavedField == PropertyField.Title;

  /// <summary>"Saved · Undo" beside the type.</summary>
  public bool IsTypeSaved => SavedField == PropertyField.DocumentType;

  /// <summary>"Saved · Undo" beside the tags.</summary>
  public bool IsTagsSaved => SavedField == PropertyField.Tags;

  partial void OnSavedFieldChanged(PropertyField value)
  {
    foreach (DocumentDayItem day in Days)
    {
      day.IsSaved = day.Field == value;
    }
  }

  /// <summary>The conflict notice (decision 8), or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasConflict))]
  public partial string? ConflictText { get; private set; }

  /// <summary><c>true</c> while the conflict notice shows (Use mine, Keep theirs).</summary>
  public bool HasConflict => ConflictText is not null;

  /// <summary>"Alex Morgan also changed the type at 14:05" after a silent second save, or <c>null</c>.</summary>
  [ObservableProperty]
  public partial string? NoteText { get; private set; }

  /// <summary>A failed save's message (with Retry), or the lost-access message; <c>null</c> for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError), nameof(CanRetry))]
  public partial string? ErrorText { get; private set; }

  /// <summary><c>true</c> while <see cref="ErrorText"/> shows.</summary>
  public bool HasError => ErrorText is not null;

  /// <summary><c>true</c> when the error offers Retry.</summary>
  public bool CanRetry => ErrorText is not null && _retry is not null;

  /// <summary>
  /// <c>true</c> while an edit isn't finished (UI-38): the title is being edited, a change is on its way to the server, a
  /// conflict or a failed save waits for an answer, or the "what changes" notice is open. A click elsewhere then leaves
  /// the Details panel open.
  /// </summary>
  public bool HasUnfinishedEdit => IsEditingTitle || _pendingChanges > 0 || HasConflict || CanRetry || Notice.IsOpen;

  /// <summary>The "Saved · Undo" timer; for tests.</summary>
  public Task SavedNoticeExpiry { get; private set; } = Task.CompletedTask;

  /// <summary>Shows the values the server sent with the document's facts.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="details"/> is null.</exception>
  public void Load(BundleDetails details)
  {
    ArgumentNullException.ThrowIfNull(details);
    _fileTitle = details.FileTitle;
    _firstFileName = details.Files.Count > 0 ? details.Files[0].FileName : null;
    _documentNumber = details.DocumentNumber;
    CanEdit = details.CanEdit;
    _canManageAccess = details.CanManageAccess;
    Apply(new BundleProperties(
      details.PropertiesVersion,
      details.Title,
      details.DocumentType,
      details.PropertiesChangedAt,
      details.PropertiesChangedBy,
      details.Status,
      details.AssignedTo,
      details.DocumentDate,
      details.DueDate,
      details.ExpiresDate));
    Tags.Clear();
    foreach (BundleTag tag in (details.Tags ?? []).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
    {
      Tags.Add(new PropertyTagItem(tag.Id, tag.Name, TagPalette.Find(tag.Color), tag.CanRemove, tag.Archived, tag.IsAccess, AccessTipFor(tag.Id, tag.IsAccess)));
    }

    if (_accessGrants is null && Tags.Any(t => t.IsAccess))
    {
      _ = LoadAccessGrantsAsync();
    }

    OnPropertyChanged(nameof(HasTags));
    OnPropertyChanged(nameof(TitlePlaceholder));
    IsLoaded = true;
  }

  /// <summary>Loads the document's values again (the document was activated, or an edit starts).</summary>
  public async Task ReloadAsync()
  {
    if (_disposed)
    {
      return;
    }

    try
    {
      BundleDetails? details = await _apiClient.GetBundleDetailsAsync(BundleId, _cancellation.Token);
      if (!_disposed && details is not null)
      {
        Load(details);
      }
    }
    catch (ScriniumApiException ex) when (IsLostAccess(ex))
    {
      Lock();
    }
    catch (ScriniumApiException)
    {
      // The values shown stay; the next save reports a problem that remains.
    }
    catch (OperationCanceledException) when (_disposed)
    {
      // Closed.
    }
  }

  /// <summary>Stops the notice timer and every call; answers that still arrive are dropped.</summary>
  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    AssigneePicker.Dispose();
    _savedNoticeTimer?.Cancel();
    _savedNoticeTimer?.Dispose();
    _cancellation.Cancel();
    _cancellation.Dispose();
  }

  /// <summary>The pencil or F2: reloads, then turns the title into a text box with the stored title (empty when none).</summary>
  [RelayCommand]
  private async Task StartEditTitleAsync()
  {
    if (!CanChange || IsEditingTitle)
    {
      return;
    }

    await ReloadAsync();
    if (!CanChange)
    {
      return;
    }

    TitleText = StoredTitle ?? string.Empty;
    IsEditingTitle = true;
  }

  /// <summary>Enter, or the box lost focus: saves the title (an empty box clears it). Does nothing while a conflict waits for a choice.</summary>
  [RelayCommand]
  private Task CommitTitleAsync()
  {
    if (!IsEditingTitle || HasConflict)
    {
      return Task.CompletedTask;
    }

    string? title = Normalize(TitleText);
    if (title == StoredTitle)
    {
      IsEditingTitle = false;
      return Task.CompletedTask;
    }

    return SaveAsync(PropertyField.Title, BundlePropertiesChange.ForTitle(title), silentResave: true);
  }

  /// <summary>Esc: leaves the title as it was.</summary>
  [RelayCommand]
  private void CancelTitle()
  {
    IsEditingTitle = false;
    ConflictText = null;
    _conflict = null;
  }

  /// <summary>Opens the type picker and loads the types (search as you type through <see cref="TypeFilterText"/>).</summary>
  [RelayCommand]
  private async Task OpenTypePickerAsync()
  {
    if (!CanChange)
    {
      return;
    }

    await ReloadAsync();
    if (!await LoadTypesAndStatusesAsync())
    {
      return;
    }

    HasDocumentTypes = _types.Count > 0;
    TypeFilterText = string.Empty;
    RefreshTypeChoices();
    IsTypePickerOpen = HasDocumentTypes && CanChange;
  }

  /// <summary>Enter in the type picker's text box: saves the first type that matches (UI-31).</summary>
  [RelayCommand]
  private Task CommitTypeAsync() =>
    DocumentTypeChoice.FirstMatch(TypeChoices, TypeFilterText) is { } choice ? SetDocumentTypeAsync(choice) : Task.CompletedTask;

  /// <summary>Saves the picked type ("No type" removes it).</summary>
  [RelayCommand]
  private Task SetDocumentTypeAsync(DocumentTypeChoice? choice)
  {
    IsTypePickerOpen = false;
    if (choice is null || !CanChange || choice.Id == _base?.DocumentType?.Id)
    {
      return Task.CompletedTask;
    }

    return SaveAsync(PropertyField.DocumentType, BundlePropertiesChange.ForDocumentType(choice.Id), silentResave: true);
  }

  /// <summary>Opens "+ Add": loads the tags the user may add and why there are none.</summary>
  [RelayCommand]
  private Task OpenTagPickerAsync() => OpenTagPickerAsync(several: false);

  /// <summary>T: opens "+ Add" and keeps it open for more tags; Enter in the empty box closes it (UI-31).</summary>
  [RelayCommand]
  private Task OpenTagPickerForSeveralAsync() => OpenTagPickerAsync(several: true);

  private async Task OpenTagPickerAsync(bool several)
  {
    _addsSeveralTags = several;
    if (IsLocked)
    {
      return;
    }

    await RefreshAddableTagsAsync();
    IsTagPickerOpen = CanAddTag;
  }

  /// <summary>Loads the tags "+ Add" offers; its enabled state and tooltip follow the answer. Never throws.</summary>
  public async Task RefreshAddableTagsAsync()
  {
    try
    {
      AddableTags? answer = await _apiClient.GetAddableTagsAsync(BundleId, _cancellation.Token);
      if (answer is null || _disposed)
      {
        // A mocked client without an answer gives null.
        return;
      }

      _addable = answer.Tags.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
      _canCreateTag = answer.CanCreate;
      AddableReason = answer.Reason;
      OnPropertyChanged(nameof(CanAddTag));
      OnPropertyChanged(nameof(AddTagTooltip));
      RefreshAddableChoices();
    }
    catch (ScriniumApiException ex) when (IsLostAccess(ex))
    {
      Lock();
    }
    catch (ScriniumApiException ex)
    {
      ShowError(ex.Message, null);
    }
    catch (OperationCanceledException) when (_disposed)
    {
      // Closed.
    }
  }

  /// <summary>Adds the picked tag; an Access tag first shows what it changes and waits for the user to confirm.</summary>
  [RelayCommand]
  private async Task AddTagAsync(TagSummary? tag)
  {
    bool several = _addsSeveralTags && IsTagPickerOpen;
    if (!several || tag is null or { IsAccess: true })
    {
      // The Access tag notice takes the picker's place while it asks.
      IsTagPickerOpen = false;
    }
    else
    {
      // The box is ready for the next tag at once.
      TagPicker.FilterText = string.Empty;
    }

    if (tag is null || IsLocked || Tags.Any(t => t.Id == tag.Id))
    {
      return;
    }

    PropertyTagItem item = new(tag.Id, tag.Name, TagPalette.Find(tag.Color), CanRemove: true, tag.Archived, tag.IsAccess, AccessTipFor(tag.Id, tag.IsAccess));
    if (tag.IsAccess && !await ConfirmAccessChangeAsync(item, add: true))
    {
      return;
    }

    await ChangeTagAsync(item, add: true);
    if (several && tag.IsAccess && !HasError && CanAddTag)
    {
      IsTagPickerOpen = true;
    }
  }

  // Enter in the empty box: done after T; after a click on "+ Add" it adds the first tag, as before.
  private Task CommitEmptyTagAsync()
  {
    if (!_addsSeveralTags)
    {
      return AddTagCommand.ExecuteAsync(TagPicker.Matches.Concat(TagPicker.AccessMatches).FirstOrDefault());
    }

    IsTagPickerOpen = false;
    return Task.CompletedTask;
  }

  /// <summary>The ✕ on a tag chip: removes the tag; an Access tag first shows what it changes and waits for the user to confirm.</summary>
  [RelayCommand]
  private async Task RemoveTagAsync(PropertyTagItem? tag)
  {
    if (tag is null || IsLocked || !tag.CanRemove)
    {
      return;
    }

    if (tag.IsAccess && !await ConfirmAccessChangeAsync(tag, add: false))
    {
      return;
    }

    await ChangeTagAsync(tag, add: false);
  }

  /// <summary>A tag chip itself (not its ✕): asks for Search filtered by the tag.</summary>
  [RelayCommand]
  private void ShowTagInSearch(PropertyTagItem? tag)
  {
    if (tag is not null)
    {
      TagFilterRequested?.Invoke(this, tag.Chip);
    }
  }

  /// <summary>Undo in "Saved · Undo": saves the value from before, through the same checks.</summary>
  [RelayCommand]
  private Task UndoAsync()
  {
    Func<Task>? undo = _undo;
    HideSavedNotice();
    return undo?.Invoke() ?? Task.CompletedTask;
  }

  /// <summary>Use mine: saves the user's value again against the version that refused it.</summary>
  [RelayCommand]
  private Task UseMineAsync()
  {
    if (_conflict is not PendingConflict conflict)
    {
      return Task.CompletedTask;
    }

    ConflictText = null;
    _conflict = null;
    Apply(conflict.Current);
    return SaveAsync(conflict.Field, conflict.Change, silentResave: false);
  }

  /// <summary>Keep theirs: drops the user's value and shows the other person's.</summary>
  [RelayCommand]
  private void KeepTheirs()
  {
    if (_conflict is not PendingConflict conflict)
    {
      return;
    }

    ConflictText = null;
    _conflict = null;
    Apply(conflict.Current);
    if (conflict.Field == PropertyField.Title)
    {
      IsEditingTitle = false;
    }
  }

  /// <summary>Retry after a network or server error.</summary>
  [RelayCommand]
  private Task RetryAsync()
  {
    Func<Task>? retry = _retry;
    ErrorText = null;
    _retry = null;
    return retry?.Invoke() ?? Task.CompletedTask;
  }

  partial void OnTypeFilterTextChanged(string value) => RefreshTypeChoices();

  private static bool IsLostAccess(ScriniumApiException ex) =>
    ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden;

  private static string? Normalize(string? title) => string.IsNullOrWhiteSpace(title) ? null : title.Trim();

  private static object? FieldValue(BundleProperties? properties, PropertyField field) => field switch
  {
    PropertyField.Title => properties?.Title,
    PropertyField.DocumentType => properties?.DocumentType?.Id,
    PropertyField.Status => properties?.Status?.Id,
    PropertyField.AssignedTo => properties?.AssignedTo?.Id,
    PropertyField.DocumentDate => properties?.DocumentDate,
    PropertyField.DueDate => properties?.DueDate,
    PropertyField.ExpiresDate => properties?.ExpiresDate,
    _ => null,
  };

  private void RefreshTypeChoices()
  {
    TypeChoices.Clear();
    foreach (DocumentTypeChoice choice in DocumentTypeChoice.Matching(_types, TypeFilterText))
    {
      TypeChoices.Add(choice);
    }
  }

  // The tags on the document count as known, so their names are never offered for creating.
  private void RefreshAddableChoices()
  {
    // Text typed for the next tag while the last one was saved stays (UI-31).
    string typed = _addsSeveralTags && IsTagPickerOpen ? TagPicker.FilterText : string.Empty;
    TagPicker.Reset(
      _addable.Where(t => Tags.All(on => on.Id != t.Id)),
      Tags.Select(t => t.Summary),
      _canCreateTag && CanChange);
    TagPicker.FilterText = typed;
  }

  private Task OnTagCreatedAsync()
  {
    TagCreated?.Invoke(this, EventArgs.Empty);
    return Task.CompletedTask;
  }

  // One save of one field. silentResave: when the server's value of this field is unchanged, save once
  // more against the new version (another field changed); a second refusal, or one from Use mine, shows the notice.
  private async Task SaveAsync(PropertyField field, BundlePropertiesChange change, bool silentResave)
  {
    ClearNotices();
    BundleProperties? before = _base;
    _pendingChanges++;
    try
    {
      BundlePropertiesSave answer = await _apiClient.UpdateBundlePropertiesAsync(BundleId, before?.PropertiesVersion ?? 1, change, _cancellation.Token);
      if (answer.IsConflict && silentResave && Equals(FieldValue(answer.Properties, field), FieldValue(before, field)))
      {
        BundleProperties other = answer.Properties;
        Apply(other);
        answer = await _apiClient.UpdateBundlePropertiesAsync(BundleId, other.PropertiesVersion, change, _cancellation.Token);
        if (!answer.IsConflict)
        {
          NoteText = AlsoChanged(before, other, field);
        }
      }

      if (answer.IsConflict)
      {
        ShowConflict(field, change, answer.Properties);
        return;
      }

      Apply(answer.Properties);
      if (field == PropertyField.Title)
      {
        IsEditingTitle = false;
      }

      ShowSaved(field, () => SaveAsync(field, UndoChange(field, before), silentResave: true));
      PropertiesSaved?.Invoke(this, answer.Properties);
    }
    catch (ScriniumApiException ex) when (IsLostAccess(ex))
    {
      Lock();
    }
    catch (ScriniumApiException ex)
    {
      ShowError(ex.Message, () => SaveAsync(field, change, silentResave));
    }
    catch (OperationCanceledException) when (_disposed)
    {
      // Closed.
    }
    finally
    {
      _pendingChanges--;
    }
  }

  // The change that brings back the value from before.
  private BundlePropertiesChange UndoChange(PropertyField field, BundleProperties? before) => field switch
  {
    PropertyField.Title => BundlePropertiesChange.ForTitle(before?.Title),
    PropertyField.DocumentType => UndoTypeChange(before),
    PropertyField.Status => BundlePropertiesChange.ForStatus(before?.Status?.Id),
    PropertyField.AssignedTo => BundlePropertiesChange.ForAssignee(before?.AssignedTo?.Id),
    PropertyField.DocumentDate => BundlePropertiesChange.ForDocumentDate(before?.DocumentDate),
    PropertyField.DueDate => BundlePropertiesChange.ForDueDate(before?.DueDate),
    PropertyField.ExpiresDate => BundlePropertiesChange.ForExpiresDate(before?.ExpiresDate),
    _ => throw new ArgumentOutOfRangeException(nameof(field), field, "This field has no undo here."),
  };

  // Asks the server what the change does and shows the notice; false when the user cancels or the question failed.
  private async Task<bool> ConfirmAccessChangeAsync(PropertyTagItem tag, bool add)
  {
    ClearNotices();
    IReadOnlyList<AccessTagEffectLine>? lines;
    _pendingChanges++;
    try
    {
      lines = await _apiClient.GetTagEffectAsync(BundleId, tag.Id, add, _cancellation.Token);
    }
    catch (ScriniumApiException ex) when (IsLostAccess(ex))
    {
      Lock();
      return false;
    }
    catch (ScriniumApiException ex)
    {
      ShowError(ex.Message, null);
      return false;
    }
    catch (OperationCanceledException) when (_disposed)
    {
      return false;
    }
    finally
    {
      _pendingChanges--;
    }

    return !_disposed && await Notice.AskAsync(tag.Name, add, lines ?? []);
  }

  private async Task ChangeTagAsync(PropertyTagItem tag, bool add)
  {
    ClearNotices();
    _pendingChanges++;
    try
    {
      bool canUndo = true;
      if (add)
      {
        await _apiClient.AddBundleTagAsync(BundleId, tag.Id, _cancellation.Token);
        InsertTag(tag);
        _addable.RemoveAll(t => t.Id == tag.Id);
      }
      else
      {
        TagRemoval? removal = await _apiClient.RemoveBundleTagAsync(BundleId, tag.Id, _cancellation.Token);
        PropertyTagItem? shown = Tags.FirstOrDefault(t => t.Id == tag.Id);
        if (shown is not null)
        {
          Tags.Remove(shown);
        }

        OnPropertyChanged(nameof(HasTags));
        if (removal is { CallerLevel: null })
        {
          // Handed on: the user can no longer see the document, and Undo isn't offered (choice 9).
          IsLocked = true;
          AccessChanged?.Invoke(this, EventArgs.Empty);
          HandedOn?.Invoke(this, EventArgs.Empty);
          return;
        }

        canUndo = removal?.CanUndo ?? true;
        if (!tag.Archived && canUndo && _addable.All(t => t.Id != tag.Id))
        {
          _addable.Add(tag.Summary with { Archived = false });
        }

        if (AddableReason == Api.AddableTags.AllApplied)
        {
          AddableReason = null;
        }

        if (removal?.CallerLevel is string level && !GrantsWrite(level))
        {
          // The user lost Write through the tag: the fields turn read-only and the values reload.
          CanEdit = false;
          await ReloadAsync();
        }
      }

      RefreshAddableChoices();
      ShowSaved(PropertyField.Tags, () => ChangeTagAsync(tag, !add), canUndo);
      if (tag.IsAccess)
      {
        AccessChanged?.Invoke(this, EventArgs.Empty);
      }
    }
    catch (ScriniumApiException ex) when (IsLostAccess(ex))
    {
      Lock();
    }
    catch (ScriniumApiException ex)
    {
      ShowError(ex.Message, () => ChangeTagAsync(tag, add));
    }
    catch (OperationCanceledException) when (_disposed)
    {
      // Closed.
    }
    finally
    {
      _pendingChanges--;
    }
  }

  private void InsertTag(PropertyTagItem tag)
  {
    if (Tags.Any(t => t.Id == tag.Id))
    {
      return;
    }

    int index = 0;
    while (index < Tags.Count && StringComparer.CurrentCultureIgnoreCase.Compare(Tags[index].Name, tag.Name) < 0)
    {
      index++;
    }

    Tags.Insert(index, tag);
    OnPropertyChanged(nameof(HasTags));
  }

  private void Apply(BundleProperties properties)
  {
    string? oldTitle = _base?.Title;
    bool first = _base is null;
    _base = properties;
    TypeLink = FilterLink.ForDocumentType(properties.DocumentType?.Id, properties.DocumentType?.Name);
    DocumentTypeText = properties.DocumentType is BundleDocumentType type
      ? new DocumentTypeChoice(type.Id, type.Name, type.Archived).Label
      : DocumentTypeChoice.None.Name;
    ApplyWork(properties);
    LastChangedText = properties.PropertiesChangedBy is string who && properties.PropertiesChangedAt is DateTimeOffset at
      ? string.Format(CultureInfo.InvariantCulture, "Last changed by {0}, {1}", who, FormatDay(at))
      : null;
    OnPropertyChanged(nameof(StoredTitle));
    OnPropertyChanged(nameof(DisplayTitle));
    if (first || oldTitle != properties.Title)
    {
      TitleChanged?.Invoke(this, EventArgs.Empty);
    }
  }

  private void ShowConflict(PropertyField field, BundlePropertiesChange change, BundleProperties current)
  {
    _conflict = new PendingConflict(field, change, current);
    string who = current.PropertiesChangedBy ?? "Someone";
    string at = FormatTime(current.PropertiesChangedAt);
    ConflictText = field == PropertyField.Title
      ? current.Title is string title
        ? string.Format(CultureInfo.InvariantCulture, "{0} changed the title to “{1}” at {2}.", who, title, at)
        : string.Format(CultureInfo.InvariantCulture, "{0} cleared the title at {1}.", who, at)
      : FieldText(current, field) is string value
        ? string.Format(CultureInfo.InvariantCulture, "{0} set the {1} to {2} at {3}.", who, NounOf(field), value, at)
        : string.Format(CultureInfo.InvariantCulture, "{0} removed the {1} at {2}.", who, NounOf(field), at);
  }

  private string AlsoChanged(BundleProperties? before, BundleProperties other, PropertyField savedField)
  {
    List<string> changed = [.. VersionedFields.Where(f => f != savedField && !Equals(FieldValue(before, f), FieldValue(other, f))).Select(NounOf)];
    return string.Format(
      CultureInfo.InvariantCulture,
      "{0} also changed the {1} at {2}.",
      other.PropertiesChangedBy ?? "Someone",
      changed.Count == 0 ? "document" : string.Join(" and the ", changed),
      FormatTime(other.PropertiesChangedAt));
  }

  private void ShowSaved(PropertyField field, Func<Task> undo, bool canUndo = true)
  {
    _savedNoticeTimer?.Cancel();
    _savedNoticeTimer?.Dispose();
    _savedNoticeTimer = new CancellationTokenSource();
    _undo = canUndo ? undo : null;
    CanUndo = canUndo;
    SavedField = field;
    SavedNoticeExpiry = HideSavedNoticeLaterAsync(_savedNoticeTimer.Token);
  }

  private async Task HideSavedNoticeLaterAsync(CancellationToken ct)
  {
    try
    {
      await Task.Delay(SavedNoticeDuration, _timeProvider, ct);
      HideSavedNotice();
    }
    catch (OperationCanceledException)
    {
      // Replaced by a newer notice, used, or closed.
    }
  }

  private void HideSavedNotice()
  {
    _savedNoticeTimer?.Cancel();
    SavedField = PropertyField.None;
    _undo = null;
    CanUndo = false;
  }

  private static bool GrantsWrite(string level) =>
    level is AccessLevels.Write or AccessLevels.Delete or AccessLevels.Manage;

  private string? AccessTipFor(Guid tagId, bool isAccess) =>
    !isAccess ? null : AccessTagText.Tip(_accessGrants?.GetValueOrDefault(tagId));

  // Loads the Access tags' grants once, for the shields' tooltips; the chips are shown again with them.
  private async Task LoadAccessGrantsAsync()
  {
    _accessGrants = [];
    try
    {
      MetadataList<AccessTagSummary>? list = await _apiClient.GetAccessTagsAsync(null, _cancellation.Token);
      if (list is null || _disposed)
      {
        return;
      }

      _accessGrants = list.Items.ToDictionary(t => t.Id, t => t.Grants);
      for (int i = 0; i < Tags.Count; i++)
      {
        if (Tags[i].IsAccess)
        {
          Tags[i] = Tags[i] with { AccessTip = AccessTipFor(Tags[i].Id, true) };
        }
      }
    }
    catch (ScriniumApiException)
    {
      // The shields keep "Access tag" as their tooltip.
    }
    catch (OperationCanceledException) when (_disposed)
    {
      // Closed.
    }
  }

  private void ShowError(string message, Func<Task>? retry)
  {
    _retry = retry;
    ErrorText = message;
  }

  private void ClearNotices()
  {
    HideSavedNotice();
    ConflictText = null;
    _conflict = null;
    NoteText = null;
    ErrorText = null;
    _retry = null;
  }

  private void Lock()
  {
    ClearNotices();
    IsLocked = true;
    IsEditingTitle = false;
    IsTypePickerOpen = false;
    IsTagPickerOpen = false;
    IsStatusPickerOpen = false;
    IsAssigneePickerOpen = false;
    ErrorText = LostAccessMessage;
  }

  private string FormatTime(DateTimeOffset? at) =>
    at is DateTimeOffset value ? TimeZoneInfo.ConvertTime(value, _zone).ToString("HH:mm", CultureInfo.InvariantCulture) : "an unknown time";

  private string FormatDay(DateTimeOffset at) =>
    TimeZoneInfo.ConvertTime(at, _zone).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);

  private sealed record PendingConflict(PropertyField Field, BundlePropertiesChange Change, BundleProperties Current);
}