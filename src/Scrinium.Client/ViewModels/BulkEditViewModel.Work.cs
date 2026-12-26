using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>The selection bar's Status, Assign and Due date (WORK-1), with the same result line and Undo as Tag and Set type.</summary>
public sealed partial class BulkEditViewModel
{
  /// <summary>Shown when the types of the documents have no statuses.</summary>
  public const string NoStatusesText = "The types of these documents have no statuses.";

  // The rows each list changes, taken when it opens.
  private IReadOnlyList<SearchResultItem> _statusTargets = [];
  private IReadOnlyList<SearchResultItem> _assignTargets = [];
  private IReadOnlyList<SearchResultItem> _dueTargets = [];
  private IReadOnlyList<StatusSummary> _statuses = [];

  /// <summary>Raised when a change gave a document a value of this filter: the filter shows from now on.</summary>
  public event EventHandler<SearchFilterKind>? ValueSet;

  /// <summary><c>true</c> while Status's list is open.</summary>
  [ObservableProperty]
  public partial bool IsStatusPopupOpen { get; set; }

  /// <summary>The text typed to find a status.</summary>
  [ObservableProperty]
  public partial string StatusFilterText { get; set; } = string.Empty;

  partial void OnStatusFilterTextChanged(string value) => RefreshStatusChoices();

  /// <summary>Status's entries matching <see cref="StatusFilterText"/>: the statuses the documents' types use, then "No status".</summary>
  public ObservableCollection<StatusChoice> StatusChoices { get; } = [];

  /// <summary><c>true</c> while Assign's list is open.</summary>
  [ObservableProperty]
  public partial bool IsAssignPopupOpen { get; set; }

  /// <summary>Assign's list.</summary>
  public AssigneePickerViewModel AssigneePicker { get; }

  /// <summary><c>true</c> while Due date's box is open.</summary>
  [ObservableProperty]
  public partial bool IsDuePopupOpen { get; set; }

  /// <summary>The date chosen in Due date's box; <see cref="SetDueCommand"/> saves it.</summary>
  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(SetDueCommand))]
  public partial DateTime? DueDay { get; set; }

  /// <summary>
  /// Returns a change's result line, e.g. "Set the status of 3 documents to Approved", "Cleared the due date of 1 document" or
  /// <see cref="NothingChangedText"/>.
  /// </summary>
  /// <param name="noun">What was changed, e.g. "status".</param>
  /// <param name="documents">Which documents, e.g. "3 documents".</param>
  /// <param name="value">The new value, or <c>null</c> when it was cleared.</param>
  public static string DescribeChange(string noun, string documents, string? value) => value is null
    ? string.Format(CultureInfo.InvariantCulture, "Cleared the {0} of {1}", noun, documents)
    : string.Format(CultureInfo.InvariantCulture, "Set the {0} of {1} to {2}", noun, documents, value);

  /// <summary>Status: opens the list for the selected results.</summary>
  [RelayCommand]
  private Task OpenStatusPopupAsync() => OpenStatusPopupForAsync(_selection());

  /// <summary>Opens the status list for these rows (S on one result that isn't ticked), or says that their types have none.</summary>
  /// <param name="rows">The results to change.</param>
  /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
  public async Task OpenStatusPopupForAsync(IReadOnlyList<SearchResultItem> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    if (rows.Count == 0)
    {
      return;
    }

    await _lists.RefreshAsync();
    List<Guid?> types = [.. rows.Select(r => r.DocumentTypeId).Distinct()];

    // One type's statuses keep the type's order; several types' go by category and name, as the filter lists them.
    HashSet<Guid> used = types.SelectMany(t => _lists.StatusesOf(t)).Select(s => s.Id).ToHashSet();
    _statuses = types.Count == 1 ? _lists.StatusesOf(types[0]) : [.. _lists.Statuses.Where(s => used.Contains(s.Id))];
    ClosePopups();
    if (_statuses.Count == 0 && rows.All(r => !r.HasStatus))
    {
      ShowProblem(NoStatusesText);
      return;
    }

    _statusTargets = rows;
    StatusFilterText = string.Empty;
    RefreshStatusChoices();
    IsStatusPopupOpen = true;
  }

  /// <summary>Enter in Status's text box: sets the first status that matches.</summary>
  [RelayCommand]
  private Task CommitStatusAsync() =>
    StatusChoice.FirstMatch(StatusChoices, StatusFilterText) is { } choice ? ChooseStatusAsync(choice) : Task.CompletedTask;

  /// <summary>Sets the chosen status ("No status" clears it) on every document.</summary>
  [RelayCommand]
  private Task ChooseStatusAsync(StatusChoice? choice)
  {
    IsStatusPopupOpen = false;
    if (choice is null)
    {
      return Task.CompletedTask;
    }

    HitStatus? status = choice.Id is Guid id ? new HitStatus(id, choice.Name, choice.Category ?? StatusCategories.New) : null;
    return ChangeWorkAsync(
      _statusTargets,
      BundlePropertiesChange.ForStatus(choice.Id),
      SearchFilterKind.Status,
      "status",
      choice.Id is null ? null : choice.Name,
      hit => hit with { Status = status });
  }

  /// <summary>Assign: opens the list for the selected results.</summary>
  [RelayCommand]
  private async Task OpenAssignPopupAsync()
  {
    IReadOnlyList<SearchResultItem> rows = _selection();
    if (rows.Count == 0)
    {
      return;
    }

    _assignTargets = rows;
    ClosePopups();
    IsAssignPopupOpen = true;

    // Who may open which document is counted after the change; for one document the list can say it.
    await AssigneePicker.OpenAsync(offersNobody: true, showsAccess: rows.Count == 1);
  }

  /// <summary>Due date: opens the box for the selected results.</summary>
  [RelayCommand]
  private void OpenDuePopup()
  {
    IReadOnlyList<SearchResultItem> rows = _selection();
    if (rows.Count > 0)
    {
      _dueTargets = rows;
      ClosePopups();
      DueDay = null;
      IsDuePopupOpen = true;
    }
  }

  /// <summary>Sets the chosen due date on every document.</summary>
  [RelayCommand(CanExecute = nameof(CanSetDue))]
  private Task SetDueAsync() => DueDay is DateTime day ? ChangeDueAsync(DateOnly.FromDateTime(day)) : Task.CompletedTask;

  private bool CanSetDue() => DueDay is not null;

  /// <summary>Takes the due date off every document.</summary>
  [RelayCommand]
  private Task ClearDueAsync() => ChangeDueAsync(null);

  private Task ChangeDueAsync(DateOnly? day)
  {
    IsDuePopupOpen = false;
    return ChangeWorkAsync(
      _dueTargets,
      BundlePropertiesChange.ForDueDate(day),
      SearchFilterKind.Due,
      "due date",
      day?.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
      hit => hit with { DueDate = day });
  }

  private Task AssignAsync(AssigneeChoice choice)
  {
    IsAssignPopupOpen = false;
    HitAssignee? assignee = choice.Id is Guid id
      ? new HitAssignee(id, choice.IsGroup ? BundleAccessEntry.GroupKind : BundleAccessEntry.UserKind, choice.Name)
      : null;
    return ChangeWorkAsync(
      _assignTargets,
      BundlePropertiesChange.ForAssignee(choice.Id),
      SearchFilterKind.AssignedTo,
      "assignee",
      choice.Id is null ? null : choice.Name,
      hit => hit with { AssignedTo = assignee });
  }

  // The names are asked for on a document, and need Write on it: the first of the documents that allows it answers.
  private async Task<IReadOnlyList<BundleAssignee>> SearchAssigneesAsync(string query, CancellationToken ct)
  {
    const int MaxAsked = 5;
    List<SearchResultItem> asked = [.. _assignTargets.Take(MaxAsked)];
    for (int i = 0; i < asked.Count; i++)
    {
      try
      {
        return await _apiClient.SearchAssigneesAsync(asked[i].BundleId, query, AssigneePickerViewModel.Limit, ct);
      }
      catch (ScriniumApiException ex) when (i < asked.Count - 1 && ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound)
      {
        // Read only, or gone: the next one.
      }
    }

    return [];
  }

  // One change of the rows' status, assignee or due date, with the result line and Undo.
  private Task ChangeWorkAsync(
    IReadOnlyList<SearchResultItem> rows,
    BundlePropertiesChange change,
    SearchFilterKind kind,
    string noun,
    string? value,
    Func<SearchHit, SearchHit> show)
  {
    if (rows.Count == 0)
    {
      return Task.CompletedTask;
    }

    return InTurnAsync(() => RunAsync(async () =>
    {
      BulkPropertiesAnswer answer = await _apiClient.ChangePropertiesAsync([.. rows.Select(r => r.BundleId)], change);
      List<BulkPropertiesResult> changed = [.. answer.Results.Where(r => r.Outcome == BulkOutcome.Changed)];
      Dictionary<Guid, SearchHit> before = HitsOf(rows);
      foreach (SearchResultItem row in Rows(rows, changed.Select(r => r.BundleId)))
      {
        row.ApplyHit(show);
      }

      if (value is not null && changed.Count > 0)
      {
        ValueSet?.Invoke(this, kind);
      }

      string documents = OnlyRow(rows) is { } only ? "\u201C" + only.Title + "\u201D" : Documents(changed.Count);
      string text = changed.Count == 0 ? NothingChangedText : DescribeChange(noun, documents, value);
      if (answer.MayNotOpen > 0)
      {
        text += string.Format(CultureInfo.InvariantCulture, ". They may not be able to open {0}", Documents(answer.MayNotOpen));
      }

      ShowResult(text, rows, answer.Results.Select(r => (r.BundleId, r.Outcome, r.Reason)));
      _undo = changed.Count == 0 ? null : () => UndoWorkAsync(rows, changed, before);
      CanUndo = _undo is not null;
    }));
  }

  // Each document goes back to its own old value; documents with the same one go in one request.
  private async Task UndoWorkAsync(IReadOnlyList<SearchResultItem> rows, IReadOnlyList<BulkPropertiesResult> changed, Dictionary<Guid, SearchHit> before)
  {
    int undone = 0;
    foreach (IGrouping<BundlePropertiesChange, BulkPropertiesResult> group in changed.Where(r => r.Previous is not null).GroupBy(r => r.Previous ?? new BundlePropertiesChange()))
    {
      BulkPropertiesAnswer answer = await _apiClient.ChangePropertiesAsync([.. group.Select(r => r.BundleId)], group.Key);
      List<Guid> back = [.. answer.Results.Where(r => r.Outcome == BulkOutcome.Changed).Select(r => r.BundleId)];
      undone += back.Count;
      foreach (SearchResultItem row in Rows(rows, back))
      {
        if (before.TryGetValue(row.BundleId, out SearchHit? old))
        {
          row.ApplyHit(hit => hit with { Status = old.Status, AssignedTo = old.AssignedTo, DueDate = old.DueDate });
        }
      }
    }

    ShowUndone(undone);
  }

  private static Dictionary<Guid, SearchHit> HitsOf(IReadOnlyList<SearchResultItem> rows) =>
    rows.Select(r => r.Hit).OfType<SearchHit>().DistinctBy(h => h.BundleId).ToDictionary(h => h.BundleId);

  private HitStatus? StatusAfterTypeChange(Guid? typeId, Guid? statusId) =>
    _lists.StatusAfterTypeChange(typeId, statusId) is { } status ? new HitStatus(status.Id, status.Name, status.Category) : null;

  // Whether undoing a type change must say which status comes back: the type's starting status would be set otherwise.
  private bool RestoresStatus(BulkTypeResult result)
  {
    IReadOnlyList<StatusSummary> statuses = _lists.StatusesOf(result.PreviousDocumentTypeId);
    return result.PreviousStatusId is Guid status ? statuses.Any(s => s.Id == status) : statuses.Count > 0;
  }

  private void RefreshStatusChoices()
  {
    Guid? current = _statusTargets.Select(r => r.Status?.Id).Distinct().ToList() is [Guid only] ? only : null;
    StatusChoices.Clear();
    foreach (StatusChoice choice in StatusChoice.Matching(_statuses, StatusFilterText, current))
    {
      StatusChoices.Add(choice);
    }
  }

  private void ClosePopups()
  {
    IsTagPopupOpen = false;
    IsTypePopupOpen = false;
    IsStatusPopupOpen = false;
    IsAssignPopupOpen = false;
    IsDuePopupOpen = false;
  }
}