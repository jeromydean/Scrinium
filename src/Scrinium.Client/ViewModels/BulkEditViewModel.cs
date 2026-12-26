using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The selection bar's <b>Tag</b> and <b>Set type</b> (POC-5, UI-26) over the selected search results. Each document
/// is changed on its own by the server, so the result says how many changed and how many couldn't be changed (listed
/// by title with the reason); Undo reverses exactly what changed. The result rows show the new type and tags at once.
/// UI-31: tagging and typing one result from the keyboard goes through here too, so the notice, the result line and Undo
/// are the same. Changes run one after the other, in the order they were asked for.
/// </summary>
public sealed partial class BulkEditViewModel : ObservableObject
{
  /// <summary>The reason shown for a document that is gone or no longer visible.</summary>
  public const string NotFoundReason = "The document is gone or you can no longer see it";

  private readonly IScriniumApiClient _apiClient;
  private readonly MetadataLists _lists;
  private readonly Func<IReadOnlyList<SearchResultItem>> _selection;
  private List<BulkTagOption> _allOptions = [];
  private Func<Task>? _undo;

  // The rows Set type changes, taken when its list opens.
  private IReadOnlyList<SearchResultItem> _typeTargets = [];
  private IReadOnlyList<DocumentTypeSummary> _types = [];

  // The last change asked for; the next one waits for it.
  private Task _lastChange = Task.CompletedTask;

  /// <summary>Creates the bulk actions over <paramref name="selection"/>.</summary>
  /// <param name="apiClient">The API client.</param>
  /// <param name="lists">The tag and type lists.</param>
  /// <param name="selection">Returns the selected rows.</param>
  /// <param name="timeProvider">The clock of the assignee picker; <c>null</c> for the computer's.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public BulkEditViewModel(IScriniumApiClient apiClient, MetadataLists lists, Func<IReadOnlyList<SearchResultItem>> selection, TimeProvider? timeProvider = null)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(lists);
    ArgumentNullException.ThrowIfNull(selection);
    _apiClient = apiClient;
    _lists = lists;
    _selection = selection;
    TagPicker = new TagPickerViewModel(apiClient, MarkAddAsync, () => _lists.LoadAsync(), () => ApplyTagsCommand.ExecuteAsync(null));
    TagPicker.FilterChanged += (_, _) => RefreshOptions();
    AssigneePicker = new AssigneePickerViewModel(SearchAssigneesAsync, AssignAsync, timeProvider ?? TimeProvider.System);
  }

  /// <summary><c>true</c> while bulk Tag's list is open.</summary>
  [ObservableProperty]
  public partial bool IsTagPopupOpen { get; set; }

  /// <summary>The "what changes" notice shown before a bulk change that adds or removes an Access tag (POC-5b).</summary>
  public AccessTagNoticeViewModel Notice { get; } = new();

  /// <summary>The notice's heading for a bulk change.</summary>
  public const string NoticeHeading = "This change affects access";

  /// <summary>Bulk Tag's tags matching the typed text: ticked, partly ticked or not.</summary>
  public ObservableCollection<BulkTagOption> TagOptions { get; } = [];

  /// <summary>The text box and Create "…" of bulk Tag (a created tag is ticked to be added).</summary>
  public TagPickerViewModel TagPicker { get; }

  /// <summary><c>true</c> while Set type's list is open.</summary>
  [ObservableProperty]
  public partial bool IsTypePopupOpen { get; set; }

  /// <summary>The text typed to find a type (UI-31).</summary>
  [ObservableProperty]
  public partial string TypeFilterText { get; set; } = string.Empty;

  /// <summary>The last tag added from the results since the app started (Shift+T adds it again, UI-31), or <c>null</c>.</summary>
  public TagSummary? LastTag { get; private set; }

  /// <summary>Set type's entries matching <see cref="TypeFilterText"/>: "No type" and the active types.</summary>
  public ObservableCollection<DocumentTypeChoice> TypeChoices { get; } = [];

  /// <summary><c>true</c> while a change or Undo is being sent.</summary>
  [ObservableProperty]
  public partial bool IsBusy { get; private set; }

  /// <summary>What the last change did, e.g. "Tagged 38 documents"; <c>null</c> before one. Announced to screen readers.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasResult), nameof(HasOutcome))]
  public partial string? ResultText { get; private set; }

  /// <summary><c>true</c> when <see cref="ResultText"/> is set.</summary>
  public bool HasResult => ResultText is not null;

  /// <summary>The documents the last change couldn't change.</summary>
  public ObservableCollection<BulkFailure> Failures { get; } = [];

  /// <summary><c>true</c> when the last change couldn't change some documents.</summary>
  public bool HasFailures => Failures.Count > 0;

  /// <summary>"2 couldn't be changed".</summary>
  public string FailureText => Failures.Count == 1 ? "1 couldn't be changed" : string.Format(CultureInfo.InvariantCulture, "{0} couldn't be changed", Failures.Count);

  /// <summary><c>true</c> while the list of documents that couldn't be changed is open.</summary>
  [ObservableProperty]
  public partial bool IsFailureListOpen { get; set; }

  /// <summary><c>true</c> when Undo is offered.</summary>
  [ObservableProperty]
  public partial bool CanUndo { get; private set; }

  /// <summary>Why the last request failed (network, server), or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError), nameof(HasOutcome))]
  public partial string? ErrorText { get; private set; }

  /// <summary><c>true</c> when <see cref="ErrorText"/> is set.</summary>
  public bool HasError => ErrorText is not null;

  /// <summary><c>true</c> when there is a result or an error to show.</summary>
  public bool HasOutcome => HasResult || HasError;

  /// <summary>Why the only refused document couldn't be changed (UI-31: a change of one result), or <c>null</c>.</summary>
  public string? OnlyFailureReason => Failures.Count == 1 ? Failures[0].Reason : null;

  /// <summary>Shown when Shift+T is pressed before any tag was used (UI-31).</summary>
  public const string NoLastTagText = "No tag used yet. Press T to choose one.";

  /// <summary>The result line when no document changed.</summary>
  public const string NothingChangedText = "Nothing changed";

  /// <summary>
  /// Returns the result line of a tag change: "Tagged 3 documents", "Untagged 1 document", "Changed the tags of 2
  /// documents", or <see cref="NothingChangedText"/>.
  /// </summary>
  public static string DescribeTagResult(bool added, bool removed, int changed) =>
    changed == 0 ? NothingChangedText : (added, removed) switch
    {
      (true, false) => "Tagged " + Documents(changed),
      (false, true) => "Untagged " + Documents(changed),
      _ => "Changed the tags of " + Documents(changed),
    };

  /// <summary>Returns the result line of a type change: "Set the type of 3 documents", "Cleared the type of 1 document" or <see cref="NothingChangedText"/>.</summary>
  public static string DescribeTypeResult(bool cleared, int changed) =>
    changed == 0 ? NothingChangedText : (cleared ? "Cleared the type of " : "Set the type of ") + Documents(changed);

  /// <summary>Forgets the last result (a new search or a cleared selection).</summary>
  public void Reset()
  {
    ResultText = null;
    ErrorText = null;
    CanUndo = false;
    _undo = null;
    Failures.Clear();
    IsFailureListOpen = false;
    ClosePopups();
    NotifyFailures();
  }

  /// <summary>Tag: opens the list of active tags (and archived ones on a selected document), each ticked as applied.</summary>
  [RelayCommand]
  private async Task OpenTagPopupAsync()
  {
    IReadOnlyList<SearchResultItem> selected = _selection();
    if (selected.Count == 0)
    {
      return;
    }

    await _lists.RefreshAsync();
    Dictionary<Guid, int> counts = selected.SelectMany(r => r.Tags).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.Count());
    IEnumerable<TagSummary> onSelected = selected.SelectMany(r => r.Tags)
      .DistinctBy(t => t.Id)
      .Where(t => _lists.ActiveTags.All(a => a.Id != t.Id))
      .Select(t => _lists.FindTag(t.Id) ?? new TagSummary(t.Id, t.Name, t.Swatch.Name, null, true));
    _allOptions = _lists.ActiveTags.Concat(onSelected)
      .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
      .Select(t => new BulkTagOption(t, counts.GetValueOrDefault(t.Id), selected.Count))
      .ToList();
    TagPicker.Reset(_lists.ActiveTags, _lists.Tags, canCreate: true);
    RefreshOptions();
    ClosePopups();
    IsTagPopupOpen = true;
  }

  /// <summary>Adds one tag to the rows (UI-31), after the changes asked for before it; an Access tag asks first.</summary>
  /// <param name="rows">The results to change.</param>
  /// <param name="tag">The tag to add.</param>
  /// <returns><c>true</c> when the server was asked and answered; <c>false</c> when the user cancelled or the request failed.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public async Task<bool> AddTagAsync(IReadOnlyList<SearchResultItem> rows, TagSummary tag)
  {
    ArgumentNullException.ThrowIfNull(rows);
    ArgumentNullException.ThrowIfNull(tag);
    bool done = false;
    await InTurnAsync(async () => done = rows.Count > 0 && await ChangeTagsAsync(rows, [tag.Id], [], new Dictionary<Guid, TagSummary> { [tag.Id] = tag }));
    return done;
  }

  /// <summary>Adds the last used tag again (Shift+T, UI-31), or says that there is none.</summary>
  /// <param name="rows">The results to change.</param>
  /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
  public Task AddLastTagAsync(IReadOnlyList<SearchResultItem> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    return InTurnAsync(async () =>
    {
      // Looked at in its turn: the tag picked just before may still be on its way.
      if (LastTag is not { } tag)
      {
        ShowProblem(NoLastTagText);
      }
      else if (rows.Count > 0)
      {
        await ChangeTagsAsync(rows, [tag.Id], [], new Dictionary<Guid, TagSummary> { [tag.Id] = tag });
      }
    });
  }

  /// <summary>Shows why something asked for from the results can't be done, in place of the last result; Undo stays.</summary>
  /// <param name="message">The text to show.</param>
  public void ShowProblem(string message)
  {
    ResultText = null;
    Failures.Clear();
    NotifyFailures();
    ErrorText = message;
  }

  /// <summary>Apply in bulk Tag: adds the ticked tags and removes the unticked ones on every selected document.</summary>
  [RelayCommand]
  private async Task ApplyTagsAsync()
  {
    IsTagPopupOpen = false;
    List<Guid> add = _allOptions.Where(o => o.Adds).Select(o => o.Tag.Id).ToList();
    List<Guid> remove = _allOptions.Where(o => o.Removes).Select(o => o.Tag.Id).ToList();
    IReadOnlyList<SearchResultItem> selected = _selection();
    if ((add.Count == 0 && remove.Count == 0) || selected.Count == 0)
    {
      return;
    }

    Dictionary<Guid, TagSummary> names = _allOptions.ToDictionary(o => o.Tag.Id, o => o.Tag);
    await InTurnAsync(() => ChangeTagsAsync(selected, add, remove, names));
  }

  // One tag change of the rows, with the notice for an Access tag, the result and Undo.
  private async Task<bool> ChangeTagsAsync(IReadOnlyList<SearchResultItem> selected, List<Guid> add, List<Guid> remove, Dictionary<Guid, TagSummary> names)
  {
    if (add.Concat(remove).Any(id => names.TryGetValue(id, out TagSummary? tag) && tag.IsAccess) && !await ConfirmAccessChangeAsync(selected, add, remove))
    {
      return false;
    }

    return await RunAsync(async () =>
    {
      IReadOnlyList<BulkTagsResult> results = await _apiClient.ChangeTagsAsync(selected.Select(r => r.BundleId).ToList(), add, remove);
      List<BulkTagsResult> changed = results.Where(r => r.Outcome == BulkOutcome.Changed).ToList();
      ApplyTags(selected, changed, names, undo: false);
      if (changed.Count > 0 && add.Count > 0 && names.TryGetValue(add[^1], out TagSummary? last))
      {
        LastTag = last;
      }

      string text = OnlyRow(selected) is { } row && changed.Count == 1 && LastTag is { } added
        ? string.Format(CultureInfo.InvariantCulture, "Added \u201C{0}\u201D to \u201C{1}\u201D", added.Name, row.Title)
        : DescribeTagResult(add.Count > 0, remove.Count > 0, changed.Count);
      ShowResult(text, selected, results.Select(r => (r.BundleId, r.Outcome, r.Reason)));
      _undo = changed.Count == 0 ? null : () => UndoTagsAsync(selected, changed, names);
      CanUndo = _undo is not null;
    });
  }

  // Shows what the change does to access, summed over the documents; false when the user cancels or the question failed.
  private async Task<bool> ConfirmAccessChangeAsync(IReadOnlyList<SearchResultItem> selected, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove)
  {
    IReadOnlyList<AccessTagEffectLine>? lines = null;
    await RunAsync(async () => lines = await _apiClient.GetBulkTagEffectAsync(selected.Select(r => r.BundleId).ToList(), add, remove));
    if (lines is null)
    {
      return false;
    }

    return lines.Count == 0 || await Notice.AskAsync(NoticeHeading, "Apply", lines);
  }

  /// <summary>Set type: opens the list of active types.</summary>
  [RelayCommand]
  private Task OpenTypePopupAsync() => OpenTypePopupForAsync(_selection());

  /// <summary>Opens the list of active types for these rows (UI-31: one result that isn't ticked).</summary>
  /// <param name="rows">The results to change.</param>
  /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
  public async Task OpenTypePopupForAsync(IReadOnlyList<SearchResultItem> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    if (rows.Count == 0)
    {
      return;
    }

    await _lists.RefreshAsync();
    _typeTargets = rows;
    _types = [.. _lists.ActiveDocumentTypes];
    TypeFilterText = string.Empty;
    RefreshTypeChoices();
    ClosePopups();
    IsTypePopupOpen = true;
  }

  /// <summary>Enter in Set type's text box: sets the first type that matches (UI-31).</summary>
  [RelayCommand]
  private Task CommitTypeAsync() =>
    DocumentTypeChoice.FirstMatch(TypeChoices, TypeFilterText) is { } choice ? ChooseTypeAsync(choice) : Task.CompletedTask;

  partial void OnTypeFilterTextChanged(string value) => RefreshTypeChoices();

  private void RefreshTypeChoices()
  {
    TypeChoices.Clear();
    foreach (DocumentTypeChoice choice in DocumentTypeChoice.Matching(_types, TypeFilterText))
    {
      TypeChoices.Add(choice);
    }
  }

  /// <summary>Sets the chosen type ("No type" clears it) on every selected document.</summary>
  [RelayCommand]
  private async Task ChooseTypeAsync(DocumentTypeChoice? choice)
  {
    IsTypePopupOpen = false;
    IReadOnlyList<SearchResultItem> selected = _typeTargets;
    if (choice is null || selected.Count == 0)
    {
      return;
    }

    await InTurnAsync(() => RunAsync(async () =>
    {
      IReadOnlyList<BulkTypeResult> results = await _apiClient.SetDocumentTypeAsync(selected.Select(r => r.BundleId).ToList(), choice.Id);
      List<BulkTypeResult> changed = results.Where(r => r.Outcome == BulkOutcome.Changed).ToList();
      HitDocumentType? type = choice.Id is Guid id ? new HitDocumentType(id, choice.Name) : null;
      Dictionary<Guid, SearchHit> before = HitsOf(selected);
      foreach (SearchResultItem row in Rows(selected, changed.Select(r => r.BundleId)))
      {
        row.ApplyProperties(type, HitTags(row));
        row.ApplyHit(hit => hit with { Status = StatusAfterTypeChange(choice.Id, hit.Status?.Id) });
        if (row.HasStatus)
        {
          ValueSet?.Invoke(this, SearchFilterKind.Status);
        }
      }

      string text = OnlyRow(selected) is { } only && changed.Count == 1
        ? string.Format(CultureInfo.InvariantCulture, choice.Id is null ? "Cleared the type of \u201C{0}\u201D" : "Set the type of \u201C{0}\u201D to {1}", only.Title, choice.Name)
        : DescribeTypeResult(choice.Id is null, changed.Count);
      ShowResult(text, selected, results.Select(r => (r.BundleId, r.Outcome, r.Reason)));
      _undo = changed.Count == 0 ? null : () => UndoTypeAsync(selected, changed, before);
      CanUndo = _undo is not null;
    }));
  }

  /// <summary>Undo: reverses exactly what the last change changed.</summary>
  [RelayCommand]
  private Task UndoAsync() => InTurnAsync(UndoLastAsync);

  private async Task UndoLastAsync()
  {
    Func<Task>? undo = _undo;
    if (undo is null)
    {
      return;
    }

    _undo = null;
    CanUndo = false;
    await RunAsync(undo);
  }

  /// <summary>"2 couldn't be changed": opens the list of those documents.</summary>
  [RelayCommand]
  private void ShowFailures() => IsFailureListOpen = HasFailures;

  // The one result changed without ticking it (UI-31), or null for a change of ticked results. Its result line names it, so
  // screen readers announce each of several changes in a row.
  private static SearchResultItem? OnlyRow(IReadOnlyList<SearchResultItem> rows) =>
    rows is [{ IsSelected: false } row] ? row : null;

  private static string Documents(int count) =>
    count == 1 ? "1 document" : string.Format(CultureInfo.InvariantCulture, "{0:N0} documents", count);

  private static IEnumerable<SearchResultItem> Rows(IReadOnlyList<SearchResultItem> selected, IEnumerable<Guid> bundleIds)
  {
    HashSet<Guid> ids = bundleIds.ToHashSet();
    return selected.Where(r => ids.Contains(r.BundleId));
  }

  private static List<HitTag> HitTags(SearchResultItem row) =>
    row.Tags.Select(t => new HitTag(t.Id, t.Name, t.Swatch.Name, t.IsAccess ? TagKinds.Access : TagKinds.Tag)).ToList();

  private static HitDocumentType? HitType(SearchResultItem row) =>
    row.DocumentTypeId is Guid id && row.DocumentTypeName is { } name ? new HitDocumentType(id, name) : null;

  // Shows each changed row's tags after adding and removing (swapped for an undo).
  private static void ApplyTags(IReadOnlyList<SearchResultItem> selected, IReadOnlyList<BulkTagsResult> changed, IReadOnlyDictionary<Guid, TagSummary> names, bool undo)
  {
    foreach (BulkTagsResult result in changed)
    {
      IReadOnlyList<Guid> added = undo ? result.Removed : result.Added;
      IReadOnlyList<Guid> removed = undo ? result.Added : result.Removed;
      foreach (SearchResultItem row in selected.Where(r => r.BundleId == result.BundleId))
      {
        List<HitTag> tags = HitTags(row).Where(t => !removed.Contains(t.Id)).ToList();
        tags.AddRange(added.Where(id => tags.All(t => t.Id != id) && names.ContainsKey(id)).Select(id => new HitTag(id, names[id].Name, names[id].Color, names[id].Kind)));
        row.ApplyProperties(HitType(row), tags);
      }
    }
  }

  private async Task UndoTagsAsync(IReadOnlyList<SearchResultItem> selected, IReadOnlyList<BulkTagsResult> changed, IReadOnlyDictionary<Guid, TagSummary> names)
  {
    // Documents that changed the same way are undone in one request.
    int undone = 0;
    foreach (IGrouping<string, BulkTagsResult> group in changed.GroupBy(r => string.Join(",", r.Added.Order()) + "|" + string.Join(",", r.Removed.Order())))
    {
      BulkTagsResult first = group.First();
      IReadOnlyList<BulkTagsResult> results = await _apiClient.ChangeTagsAsync(group.Select(r => r.BundleId).ToList(), first.Removed, first.Added);
      List<BulkTagsResult> back = results.Where(r => r.Outcome == BulkOutcome.Changed).ToList();
      undone += back.Count;
      ApplyTags(selected, group.Where(r => back.Any(b => b.BundleId == r.BundleId)).ToList(), names, undo: true);
    }

    ShowUndone(undone);
  }

  private async Task UndoTypeAsync(IReadOnlyList<SearchResultItem> selected, IReadOnlyList<BulkTypeResult> changed, Dictionary<Guid, SearchHit> before)
  {
    // Each document goes back to its own old type and status, grouped by both. A status that can't be picked any more is left
    // to the server, which sets the type's starting status.
    int undone = 0;
    foreach (IGrouping<(Guid? Type, Guid? Status, bool Restores), BulkTypeResult> group in changed.GroupBy(r => (r.PreviousDocumentTypeId, r.PreviousStatusId, RestoresStatus(r))))
    {
      List<Guid> ids = group.Select(r => r.BundleId).ToList();
      List<Guid> back = group.Key.Restores
        ? (await _apiClient.ChangePropertiesAsync(ids, BundlePropertiesChange.ForTypeAndStatus(group.Key.Type, group.Key.Status))).Results.Where(r => r.Outcome == BulkOutcome.Changed).Select(r => r.BundleId).ToList()
        : (await _apiClient.SetDocumentTypeAsync(ids, group.Key.Type)).Where(r => r.Outcome == BulkOutcome.Changed).Select(r => r.BundleId).ToList();
      undone += back.Count;
      HitDocumentType? type = group.Key.Type is Guid id ? new HitDocumentType(id, _lists.FindDocumentType(id)?.Name ?? string.Empty) : null;
      foreach (SearchResultItem row in Rows(selected, back))
      {
        row.ApplyProperties(type is { Name.Length: > 0 } ? type : null, HitTags(row));
        row.ApplyHit(hit => hit with
        {
          Status = group.Key.Restores ? before.GetValueOrDefault(row.BundleId)?.Status : StatusAfterTypeChange(group.Key.Type, null),
        });
      }
    }

    ShowUndone(undone);
  }

  private void ShowUndone(int undone)
  {
    ResultText = "Undid the change to " + Documents(undone);
    Failures.Clear();
    NotifyFailures();
  }

  private void ShowResult(string text, IReadOnlyList<SearchResultItem> selected, IEnumerable<(Guid BundleId, BulkOutcome Outcome, string? Reason)> results)
  {
    Failures.Clear();
    foreach ((Guid bundleId, BulkOutcome outcome, string? reason) in results.Where(r => r.Outcome is BulkOutcome.Forbidden or BulkOutcome.NotFound))
    {
      string title = selected.FirstOrDefault(r => r.BundleId == bundleId)?.Title ?? bundleId.ToString();
      Failures.Add(new BulkFailure(title, outcome == BulkOutcome.NotFound ? NotFoundReason : reason ?? DocumentPropertiesViewModel.ReadOnlyReason));
    }

    ResultText = text;
    NotifyFailures();
  }

  private void NotifyFailures()
  {
    OnPropertyChanged(nameof(HasFailures));
    OnPropertyChanged(nameof(FailureText));
    OnPropertyChanged(nameof(OnlyFailureReason));
  }

  // Runs a change once the ones asked for before it are done.
  private Task InTurnAsync(Func<Task> change)
  {
    _lastChange = AfterAsync(_lastChange, change);
    return _lastChange;
  }

  private static async Task AfterAsync(Task previous, Func<Task> change)
  {
    // An unexpected failure was already thrown to whoever asked for that change.
    await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
    await change();
  }

  // Returns false when the server couldn't be asked; the error is shown then.
  private async Task<bool> RunAsync(Func<Task> action)
  {
    IsBusy = true;
    ErrorText = null;
    try
    {
      await action();
      return true;
    }
    catch (ScriniumApiException ex)
    {
      ErrorText = ex.Message;
      return false;
    }
    finally
    {
      IsBusy = false;
    }
  }

  // A tag picked or created in the text box is ticked to be added (a new one joins the list).
  private Task MarkAddAsync(TagSummary tag)
  {
    BulkTagOption? option = _allOptions.FirstOrDefault(o => o.Tag.Id == tag.Id);
    if (option is null)
    {
      option = new BulkTagOption(tag, 0, Math.Max(_selection().Count, 1));
      _allOptions.Add(option);
      _allOptions = _allOptions.OrderBy(o => o.Tag.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    option.MarkAdd();
    TagPicker.FilterText = string.Empty;
    RefreshOptions();
    return Task.CompletedTask;
  }

  private void RefreshOptions()
  {
    string filter = TagPicker.NewTagName;
    TagOptions.Clear();
    foreach (BulkTagOption option in _allOptions.Where(o => o.Tag.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
    {
      TagOptions.Add(option);
    }
  }
}