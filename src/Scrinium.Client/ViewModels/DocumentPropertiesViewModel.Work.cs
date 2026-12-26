using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The status, the assignee and the three dates of a document in Details (WORK-1). A row shows when it has a value; the Status
/// and Assigned to rows also show when the document's type has statuses. Everything else is behind "Add…".
/// </summary>
public sealed partial class DocumentPropertiesViewModel
{
  /// <summary>Shown when the status of a document without a type is asked for (S).</summary>
  public const string NoTypeForStatusReason = "Set a document type first; it decides which statuses there are.";

  /// <summary>Shown when the document's type has no statuses.</summary>
  public const string NoStatusesReason = "This document type has no statuses; a Records manager adds them in Settings → Document types.";

  /// <summary>Who can help when the user may not share the document with its assignee.</summary>
  public const string AskManagerText = "Ask someone who has Manage on it to share it.";

  // The fields that are saved against the document's version, in the order they are named.
  private static readonly PropertyField[] VersionedFields =
  [
    PropertyField.Title,
    PropertyField.DocumentType,
    PropertyField.Status,
    PropertyField.AssignedTo,
    PropertyField.DocumentDate,
    PropertyField.DueDate,
    PropertyField.ExpiresDate,
  ];

  private bool _canManageAccess;

  // Every type and status, archived ones too; empty until a picker opened or the document's type was looked up.
  private IReadOnlyList<DocumentTypeSummary> _allTypes = [];
  private IReadOnlyList<StatusSummary> _allStatuses = [];
  private bool _statusesAsked;

  // The user chose "Assigned to" under "Add…".
  private bool _assigneeAdded;

  /// <summary>The status shown, e.g. "Approved", or "No status".</summary>
  [ObservableProperty]
  public partial string StatusText { get; private set; } = StatusFilterViewModel.NoStatusName;

  /// <summary>The status's category, which sets its colour; <c>null</c> without a status.</summary>
  [ObservableProperty]
  public partial string? StatusCategory { get; private set; }

  /// <summary>Since when the document has the status, e.g. "since 12 Dec"; empty when unknown.</summary>
  [ObservableProperty]
  public partial string StatusSinceText { get; private set; } = string.Empty;

  /// <summary>The status as a filter of the search; <c>null</c> without one.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasStatus))]
  public partial FilterLink? StatusLink { get; private set; }

  /// <summary><c>true</c> when the document has a status.</summary>
  public bool HasStatus => StatusLink is not null;

  /// <summary><c>true</c> when the document's type has a status to pick.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(StatusPickerTooltip))]
  public partial bool HasStatusChoices { get; private set; }

  /// <summary>Whether the Status row shows.</summary>
  [ObservableProperty]
  public partial bool IsStatusRowShown { get; private set; }

  /// <summary>The status button's tooltip: why it's disabled, or what it does.</summary>
  public string StatusPickerTooltip => EditDisabledReason ?? (HasStatusChoices ? "Choose the status (S)" : NoStatusesReason);

  /// <summary><c>true</c> while the status picker is open.</summary>
  [ObservableProperty]
  public partial bool IsStatusPickerOpen { get; set; }

  /// <summary>The status picker's search text.</summary>
  [ObservableProperty]
  public partial string StatusFilterText { get; set; } = string.Empty;

  partial void OnStatusFilterTextChanged(string value) => RefreshStatusChoices();

  /// <summary>The status picker's entries: the type's statuses in their order, then "No status".</summary>
  public ObservableCollection<StatusChoice> StatusChoices { get; } = [];

  /// <summary>"Saved · Undo" beside the status.</summary>
  public bool IsStatusSaved => SavedField == PropertyField.Status;

  /// <summary>Whom the document is assigned to: "You", a name, or "Nobody".</summary>
  [ObservableProperty]
  public partial string AssigneeText { get; private set; } = AssigneeChoice.Nobody.Name;

  /// <summary>The assignee as a filter of the search; <c>null</c> without one.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasAssignee))]
  public partial FilterLink? AssigneeLink { get; private set; }

  /// <summary><c>true</c> when the document is assigned to someone.</summary>
  public bool HasAssignee => AssigneeLink is not null;

  /// <summary><c>true</c> when it is assigned to a group (shown with an icon).</summary>
  [ObservableProperty]
  public partial bool IsAssigneeGroup { get; private set; }

  /// <summary>Whether the Assigned to row shows.</summary>
  [ObservableProperty]
  public partial bool IsAssigneeRowShown { get; private set; }

  /// <summary>The assignee button's tooltip: why it's disabled, or what it does.</summary>
  public string AssigneePickerTooltip => EditDisabledReason ?? "Choose a person or group";

  /// <summary><c>true</c> while the assignee picker is open.</summary>
  [ObservableProperty]
  public partial bool IsAssigneePickerOpen { get; set; }

  /// <summary>The assignee picker's list.</summary>
  public AssigneePickerViewModel AssigneePicker { get; }

  /// <summary>"Saved · Undo" beside the assignee.</summary>
  public bool IsAssigneeSaved => SavedField == PropertyField.AssignedTo;

  /// <summary>"Dana Smith may not be able to open this document.", or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasAssigneeWarning), nameof(CanGiveAccess), nameof(MustAskForAccess))]
  public partial string? AssigneeWarning { get; private set; }

  /// <summary><c>true</c> while the assignee may not be able to open the document.</summary>
  public bool HasAssigneeWarning => AssigneeWarning is not null;

  /// <summary>Whether the warning offers "Give Write access" (the user has Manage).</summary>
  public bool CanGiveAccess => HasAssigneeWarning && _canManageAccess && !IsLocked;

  /// <summary>Whether the warning says to ask someone else (<see cref="AskManagerText"/>).</summary>
  public bool MustAskForAccess => HasAssigneeWarning && !CanGiveAccess;

  /// <summary>The document date, the due date and the expiry date.</summary>
  public IReadOnlyList<DocumentDayItem> Days { get; }

  /// <summary><c>true</c> when "Add…" has something to offer.</summary>
  public bool CanAddRow => CanChange && (CanAddAssignee || Days.Any(d => !d.IsShown));

  /// <summary><c>true</c> when "Add…" offers the assignee.</summary>
  public bool CanAddAssignee => !IsAssigneeRowShown;

  /// <summary>S or the Status row: opens the status picker, or says why there is nothing to pick.</summary>
  [RelayCommand]
  private async Task OpenStatusPickerAsync()
  {
    if (!CanChange)
    {
      return;
    }

    await ReloadAsync();
    if (!await LoadTypesAndStatusesAsync() || !CanChange)
    {
      return;
    }

    RefreshWorkRows();
    if (!HasStatusChoices && !HasStatus)
    {
      ShowError(_base?.DocumentType is null ? NoTypeForStatusReason : NoStatusesReason, null);
      return;
    }

    StatusFilterText = string.Empty;
    RefreshStatusChoices();
    IsStatusPickerOpen = true;
  }

  /// <summary>Enter in the status picker's text box: saves the first status that matches.</summary>
  [RelayCommand]
  private Task CommitStatusAsync() =>
    StatusChoice.FirstMatch(StatusChoices, StatusFilterText) is { } choice ? SetStatusAsync(choice) : Task.CompletedTask;

  /// <summary>Saves the picked status ("No status" removes it).</summary>
  [RelayCommand]
  private Task SetStatusAsync(StatusChoice? choice)
  {
    IsStatusPickerOpen = false;
    return choice is null || !CanChange || choice.Id == _base?.Status?.Id
      ? Task.CompletedTask
      : SaveAsync(PropertyField.Status, BundlePropertiesChange.ForStatus(choice.Id), silentResave: true);
  }

  /// <summary>Opens the assignee picker; under "Add…" this also shows the row.</summary>
  [RelayCommand]
  private async Task OpenAssigneePickerAsync()
  {
    if (!CanChange)
    {
      return;
    }

    await ReloadAsync();
    if (!CanChange)
    {
      return;
    }

    _assigneeAdded = true;
    RefreshWorkRows();
    IsAssigneePickerOpen = true;
    await AssigneePicker.OpenAsync(offersNobody: HasAssignee, showsAccess: true);
  }

  /// <summary>"Add…": shows the row of a date.</summary>
  [RelayCommand]
  private void AddDay(DocumentDayItem? day)
  {
    if (day is not null && CanChange)
    {
      day.IsShown = true;
      OnPropertyChanged(nameof(CanAddRow));
    }
  }

  /// <summary>"Give Write access" in the warning: shares the document with its assignee.</summary>
  [RelayCommand]
  private async Task GiveAccessAsync()
  {
    if (!CanGiveAccess || _base?.AssignedTo is not { } assignee)
    {
      return;
    }

    ClearNotices();
    _pendingChanges++;
    try
    {
      await _apiClient.UpdateBundleAccessAsync(BundleId, [new AccessChange(assignee.Id, AccessLevels.Write)], [], [], _cancellation.Token);
      AssigneeWarning = null;
      AccessChanged?.Invoke(this, EventArgs.Empty);
      await ReloadAsync();
    }
    catch (ScriniumApiException ex)
    {
      ShowError(ex.Message, GiveAccessAsync);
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

  private Task AssignAsync(AssigneeChoice choice)
  {
    IsAssigneePickerOpen = false;
    return !CanChange || choice.Id == _base?.AssignedTo?.Id
      ? Task.CompletedTask
      : SaveAsync(PropertyField.AssignedTo, BundlePropertiesChange.ForAssignee(choice.Id), silentResave: true);
  }

  private Task SaveDayAsync(DocumentDayItem item, DateOnly? day)
  {
    if (!CanChange || Equals(FieldValue(_base, item.Field), day))
    {
      return Task.CompletedTask;
    }

    BundlePropertiesChange change = item.Field switch
    {
      PropertyField.DocumentDate => BundlePropertiesChange.ForDocumentDate(day),
      PropertyField.DueDate => BundlePropertiesChange.ForDueDate(day),
      _ => BundlePropertiesChange.ForExpiresDate(day),
    };
    return SaveAsync(item.Field, change, silentResave: true);
  }

  // The old type with the old status, when it can still be picked; without it the server sets the type's starting status.
  private BundlePropertiesChange UndoTypeChange(BundleProperties? before)
  {
    Guid? type = before?.DocumentType?.Id;
    IReadOnlyList<StatusSummary> statuses = StatusesOf(type);
    bool restores = before?.Status is { } status ? statuses.Any(s => s.Id == status.Id) : statuses.Count > 0;
    return restores ? BundlePropertiesChange.ForTypeAndStatus(type, before?.Status?.Id) : BundlePropertiesChange.ForDocumentType(type);
  }

  private IReadOnlyList<StatusSummary> StatusesOf(Guid? typeId) =>
    _allTypes.FirstOrDefault(t => t.Id == typeId)?.StatusIds is { } ids
      ? [.. ids.Select(id => _allStatuses.FirstOrDefault(s => s.Id == id)).OfType<StatusSummary>().Where(s => !s.Archived)]
      : [];

  // Loads the lists the pickers offer; false when that failed, with the error shown.
  private async Task<bool> LoadTypesAndStatusesAsync()
  {
    try
    {
      MetadataList<DocumentTypeSummary>? types = await _apiClient.GetDocumentTypesAsync(null, _cancellation.Token);
      MetadataList<StatusSummary>? statuses = await _apiClient.GetStatusesAsync(null, _cancellation.Token);
      _allTypes = types?.Items ?? [];
      _allStatuses = statuses?.Items ?? [];
      _types = _allTypes.Where(t => !t.Archived).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
      _statusesAsked = true;
      return true;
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
  }

  // Whether the type has statuses decides if the empty Status and Assigned to rows show. Asked once, and never an error: the
  // rows then stay behind "Add…".
  private async Task LookUpStatusesAsync()
  {
    _statusesAsked = true;
    try
    {
      MetadataList<DocumentTypeSummary>? types = await _apiClient.GetDocumentTypesAsync(null, _cancellation.Token);
      if (types is null || types.Items.All(t => t.StatusIds is not { Count: > 0 }))
      {
        return;
      }

      MetadataList<StatusSummary>? statuses = await _apiClient.GetStatusesAsync(null, _cancellation.Token);
      if (!_disposed && statuses is not null)
      {
        _allTypes = types.Items;
        _allStatuses = statuses.Items;
        RefreshWorkRows();
      }
    }
    catch (ScriniumApiException)
    {
      _statusesAsked = false;
    }
    catch (OperationCanceledException) when (_disposed)
    {
      // Closed.
    }
  }

  private void ApplyWork(BundleProperties properties)
  {
    StatusText = properties.Status is { } status ? status.Archived ? status.Name + " (archived)" : status.Name : StatusFilterViewModel.NoStatusName;
    StatusCategory = properties.Status?.Category;
    StatusSinceText = properties.Status?.Since is DateTimeOffset since ? "since " + ShortDay(since) : string.Empty;
    StatusLink = properties.Status is { } linked ? FilterLink.ForStatus(linked.Id, linked.Name, linked.Category) : null;
    BundleAssignee? assignee = properties.AssignedTo;
    AssigneeText = assignee is null ? AssigneeChoice.Nobody.Name : assignee.IsMe ? "You" : assignee.DisplayName;
    AssigneeLink = assignee is null ? null : FilterLink.ForAssignee(assignee.Id, assignee.DisplayName, assignee.IsMe);
    IsAssigneeGroup = assignee?.Kind == BundleAccessEntry.GroupKind;
    AssigneeWarning = assignee is { MayOpen: false } && CanEdit
      ? assignee.DisplayName + " may not be able to open this document."
      : null;
    foreach (DocumentDayItem day in Days)
    {
      day.Show(FieldValue(properties, day.Field) as DateOnly?);
    }

    RefreshWorkRows();
    if (CanEdit && !_statusesAsked && properties.DocumentType is not null)
    {
      _ = LookUpStatusesAsync();
    }
  }

  private void RefreshWorkRows()
  {
    HasStatusChoices = StatusesOf(_base?.DocumentType?.Id).Count > 0;
    IsStatusRowShown = HasStatus || (CanEdit && HasStatusChoices);
    IsAssigneeRowShown = HasAssignee || (CanEdit && (HasStatusChoices || _assigneeAdded));
    OnPropertyChanged(nameof(CanAddAssignee));
    OnPropertyChanged(nameof(CanAddRow));
    OnPropertyChanged(nameof(CanGiveAccess));
    OnPropertyChanged(nameof(MustAskForAccess));
  }

  private void RefreshStatusChoices()
  {
    StatusChoices.Clear();
    foreach (StatusChoice choice in StatusChoice.Matching(StatusesOf(_base?.DocumentType?.Id), StatusFilterText, _base?.Status?.Id))
    {
      StatusChoices.Add(choice);
    }
  }

  private static string NounOf(PropertyField field) => field switch
  {
    PropertyField.Title => "title",
    PropertyField.DocumentType => "type",
    PropertyField.Status => "status",
    PropertyField.AssignedTo => "assignee",
    PropertyField.DocumentDate => "document date",
    PropertyField.DueDate => "due date",
    PropertyField.ExpiresDate => "expiry date",
    _ => "document",
  };

  private static string? FieldText(BundleProperties properties, PropertyField field) => field switch
  {
    PropertyField.DocumentType => properties.DocumentType?.Name,
    PropertyField.Status => properties.Status?.Name,
    PropertyField.AssignedTo => properties.AssignedTo?.DisplayName,
    _ => (FieldValue(properties, field) as DateOnly?)?.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
  };

  // "12 Dec", with the year when it isn't this one.
  private string ShortDay(DateTimeOffset at)
  {
    DateTimeOffset local = TimeZoneInfo.ConvertTime(at, _zone);
    return local.ToString(local.Year == TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _zone).Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
  }
}