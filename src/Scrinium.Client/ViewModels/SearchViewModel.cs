using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.Preferences;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The search box, the filter panel and its chips, the sort, the result list (which loads more pages
/// as the user scrolls) and the preview of the selected result. Thumbnails are fetched only for rows
/// on screen (<see cref="Thumbnails"/>). File types, the upload preset and the dates apply at once,
/// after <see cref="FilterDebounce"/> so several clicks send one search. After each search's first page answers, the
/// filter counts are asked for separately (POC-6, <see cref="Facets"/>): results never wait for them, and paging and a
/// sort change don't ask again. The results show as a list, a table or a grid (UI-30, <see cref="ResultView"/>), all
/// over the same <see cref="Results"/>; the view is kept on the machine (<see cref="LocalPreferencesService"/>). Every
/// sort runs on the server, as a field and a direction. The search starts, and starts again after <see cref="Clear"/>, with
/// the person's default sort (PREF-1); sorting during a session never changes that default.
/// </summary>
public sealed partial class SearchViewModel : ObservableObject, IDisposable
{
  /// <summary>How many results one page loads.</summary>
  public const int PageSize = 50;

  /// <summary>How long after the last click on a filter that applies at once the search runs.</summary>
  public static readonly TimeSpan FilterDebounce = TimeSpan.FromMilliseconds(300);

  /// <summary>The most results the list loads (UI-35); the API serves no search deeper than this.</summary>
  public const int MaxResults = 10_000;

  /// <summary>The most results that can be selected at once (UI-26; the bulk API's limit).</summary>
  public const int MaxSelection = 100;

  /// <summary>Shown when a selection would go past <see cref="MaxSelection"/>.</summary>
  public const string SelectionLimitMessage = "You can select up to 100 documents at once.";

  private readonly IScriniumApiClient _apiClient;
  private readonly TimeProvider _timeProvider;
  private readonly LocalPreferencesService _preferences;

  // Bumped by every search and by Clear; an answer for an older generation is dropped.
  private int _generation;
  private string _currentQuery = string.Empty;
  private SearchFilters _currentFilters = SearchFilters.None;
  private SearchSort _currentSort = SearchSort.Relevance;
  private bool _hasResults;

  // Set once a search was sent, answered or not; Refresh repeats it (UI-43).
  private bool _hasSearched;

  // The next page on its way; cancelled by a new search, Clear and Dispose.
  private CancellationTokenSource? _loadMoreCancel;

  // Set while a command changes several filters itself, so their changes don't schedule a search.
  private int _usedFiltersGeneration;
  private bool _suppressFilterApply;
  private CancellationTokenSource? _filterDebounce;

  // Where a Shift+click range starts (UI-26).
  private SearchResultItem? _selectionAnchor;

  // POC-6: bumped by every facets request, by a new search and by Clear; an older answer is dropped.
  private int _facetsGeneration;
  private CancellationTokenSource? _facetsCancel;

  // The query and filters the shown counts were asked for, so a sort change with the same ones doesn't ask again.
  private string? _facetsKey;

  // Set while a sort change runs the search.
  private bool _sortChanged;

  // Set while SetSort changes the field and the direction together, so the change searches once.
  private bool _settingSort;

  // The sort SetSort last applied; the box sets SelectedSortField before SetSort runs, so changes are measured
  // against this rather than against the properties.
  private SearchSort _appliedSort = SearchSort.Relevance;

  // Set once the saved view is applied, so applying it isn't saved again.
  private bool _preferencesLoaded;

  /// <summary>Creates the search screen; it starts in the view and with the default sort <paramref name="preferences"/> hold.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchViewModel(IScriniumApiClient apiClient, TimeProvider timeProvider, MetadataLists lists, LocalPreferencesService preferences)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(lists);
    ArgumentNullException.ThrowIfNull(preferences);
    _apiClient = apiClient;
    _timeProvider = timeProvider;
    _preferences = preferences;
    ResultView = preferences.Current.View;
    _preferencesLoaded = true;
    preferences.Changed += OnPreferencesChanged;
    Lists = lists;
    Filters.SetLists(lists.DocumentTypes, lists.Tags, lists.AccessTip, lists.Statuses);
    Filters.SetRouting(lists.HasRoutedTags);
    lists.Changed += (_, _) =>
    {
      Filters.SetLists(Lists.DocumentTypes, Lists.Tags, Lists.AccessTip, Lists.Statuses);
      Filters.SetRouting(Lists.HasRoutedTags);
    };

    // Before the subscription: a pinned panel that is open from the start asks for no lists; signing in loads them.
    Filters.Panel.PropertyChanged += OnFiltersPanelChanged;
    QuickFilters = new QuickFiltersViewModel(Filters);
    QuickFilters.Opened += (_, _) => PendingListRefresh = Lists.RefreshAsync();
    QuickFilters.ShownChanged += (_, _) => RefreshFilterChips();
    Thumbnails = new ResultThumbnailLoader(apiClient);
    Preview = new PreviewViewModel(apiClient, timeProvider);
    Preview.TagFilterRequested += (_, tag) => _ = FilterByTagCommand.ExecuteAsync(tag);
    Preview.FilterRequested += (_, link) => _ = FilterByCommand.ExecuteAsync(link);
    Preview.TagCreated += (_, _) => _ = Lists.LoadAsync();
    Preview.PropertiesSaved += (_, saved) => ShowSaved(saved);
    Bulk = new BulkEditViewModel(apiClient, lists, () => SelectedItems, timeProvider);
    Bulk.ValueSet += (_, kind) => Filters.MarkUsed(kind);
    Tagging = new ResultTaggingViewModel(apiClient, lists, Bulk);
    TableColumns = new ResultTableColumnsViewModel(preferences, Filters);
    ApplyDefaultSort();
    Results.CollectionChanged += (_, _) => NotifyResultState();
    Filters.AppliesAtOnceChanged += OnFiltersAppliesAtOnce;
    Filters.FacetLimitsChanged += (_, _) =>
    {
      if (_hasResults)
      {
        PendingFacets = LoadFacetsAsync(_currentQuery, _currentFilters);
      }
    };
    Filters.PropertyChanged += (_, _) =>
    {
      RefreshFilterChips();
      RefreshSortOptions();
    };
    RefreshSortOptions();
    foreach (SearchFileTypeOption option in Filters.FileTypes)
    {
      option.PropertyChanged += (_, _) => RefreshFilterChips();
    }
  }

  /// <summary>The search text.</summary>
  [ObservableProperty]
  public partial string Query { get; set; } = string.Empty;

  /// <summary>The tag and document type lists the filter panel offers (POC-5), shared with the rest of the app.</summary>
  public MetadataLists Lists { get; }

  /// <summary>The filter panel. Its values apply when the search runs.</summary>
  public SearchFiltersViewModel Filters { get; } = new();

  /// <summary>The quick filter row above the results (UI-46), over the same <see cref="Filters"/>.</summary>
  public QuickFiltersViewModel QuickFilters { get; }

  /// <summary>Closes the filter overlay and the quick filter row's open list.</summary>
  /// <returns><c>true</c> when one was open.</returns>
  public bool DismissFilters() => Filters.Panel.Dismiss() | QuickFilters.Close();

  /// <summary>One chip per set filter that no quick filter button shows (UI-46), in the panel's order.</summary>
  public ObservableCollection<SearchFilterChip> FilterChips { get; } = [];

  /// <summary><c>true</c> when at least one filter chip is shown.</summary>
  public bool HasFilterChips => FilterChips.Count > 0;

  /// <summary>
  /// What the results are sorted by (the sort box). Choosing a field gives it its default direction and searches
  /// again once a search has answered.
  /// </summary>
  [ObservableProperty]
  public partial SearchSortField SelectedSortField { get; set; } = SearchSortField.Relevance;

  /// <summary><c>true</c> when the order is descending; ignored for relevance.</summary>
  [ObservableProperty]
  public partial bool IsSortDescending { get; private set; }

  /// <summary><c>true</c> when the direction can be reversed: every field but relevance.</summary>
  public bool CanReverseSort => SelectedSortField != SearchSortField.Relevance;

  /// <summary>The order in words, e.g. "Sorted by Title, A to Z" or "Sorted by relevance".</summary>
  public string SortDescription => SearchSortMapping.Describe(SelectedSortField, IsSortDescending);

  /// <summary>The reverse button's tooltip and accessible name, e.g. "Reverse order (now A to Z)".</summary>
  public string ReverseSortLabel => CanReverseSort
    ? "Reverse order (now " + SearchSortMapping.DirectionText(SelectedSortField, IsSortDescending) + ")"
    : "Reverse order (not for relevance)";

  /// <summary>The order the API is asked for.</summary>
  public SearchSort CurrentSort => SearchSortMapping.ToSort(SelectedSortField, IsSortDescending);

  /// <summary>The table's Type header (sorts by file type).</summary>
  public SortColumnHeader TypeHeader { get; } = new(SearchSortField.FileType, "Type", "type");

  /// <summary>The table's No. header (sorts by document number).</summary>
  public SortColumnHeader NumberHeader { get; } = new(SearchSortField.DocumentNumber, "No.", "number");

  /// <summary>The table's Title header.</summary>
  public SortColumnHeader TitleHeader { get; } = new(SearchSortField.Title, "Title", "title");

  /// <summary>The table's Pages header.</summary>
  public SortColumnHeader PagesHeader { get; } = new(SearchSortField.Pages, "Pages", "pages");

  /// <summary>The table's Author header.</summary>
  public SortColumnHeader AuthorHeader { get; } = new(SearchSortField.Author, "Author", "author");

  /// <summary>The table's Uploaded header.</summary>
  public SortColumnHeader UploadedHeader { get; } = new(SearchSortField.Uploaded, "Uploaded", "uploaded");

  /// <summary>The table's Due header (WORK-1).</summary>
  public SortColumnHeader DueHeader { get; } = new(SearchSortField.Due, "Due", "due date");

  /// <summary>The table's Document date header (WORK-1).</summary>
  public SortColumnHeader DocumentDateHeader { get; } = new(SearchSortField.DocumentDate, "Dated", "document date");

  /// <summary>The table's columns and their widths (UI-47).</summary>
  public ResultTableColumnsViewModel TableColumns { get; }

  /// <summary>
  /// The sort box's entries: the due and the document date only while a document uses them (WORK-1) or the results are sorted by
  /// them.
  /// </summary>
  public ObservableCollection<SearchSortFieldOption> SortOptions { get; } = [];

  private void RefreshSortOptions() => FilterRows.Replace(SortOptions, SearchSortFieldOption.All.Where(o => o.Field == SelectedSortField || o.Field switch
  {
    SearchSortField.Due => Filters.IsDueVisible,
    SearchSortField.DocumentDate => Filters.IsDocumentDateVisible,
    _ => true,
  }));

  /// <summary>The question which optional filters are used (WORK-1), last asked; for tests.</summary>
  public Task PendingUsedFilters { get; private set; } = Task.CompletedTask;

  /// <summary>Asks which of the optional filters the user's documents use (WORK-1: at sign-in and with F5). Never faults.</summary>
  public void RefreshUsedFilters() => PendingUsedFilters = LoadUsedFiltersAsync(++_usedFiltersGeneration);

  /// <summary>Hides the optional filters again (sign-out).</summary>
  public void ForgetUsedFilters()
  {
    _usedFiltersGeneration++;
    Filters.Used = UsedFilters.None;
  }

  private async Task LoadUsedFiltersAsync(int generation)
  {
    try
    {
      // A mocked client without an answer gives null.
      UsedFilters? used = await _apiClient.GetUsedFiltersAsync();
      if (used is not null && generation == _usedFiltersGeneration)
      {
        Filters.Used = used;
      }
    }
    catch (ScriniumApiException)
    {
      // What is shown stays; the counts of the next search show a filter that is used, too.
    }
  }

  /// <summary>Shows a document's saved values on its result row, and the filters they use (WORK-1).</summary>
  /// <param name="saved">The document and its values.</param>
  /// <exception cref="ArgumentNullException"><paramref name="saved"/> is null.</exception>
  public void ShowSaved(SavedProperties saved)
  {
    ArgumentNullException.ThrowIfNull(saved);
    BundleProperties values = saved.Properties;
    foreach ((SearchFilterKind kind, bool isSet) in new[]
    {
      (SearchFilterKind.Status, values.Status is not null),
      (SearchFilterKind.AssignedTo, values.AssignedTo is not null),
      (SearchFilterKind.DocumentDate, values.DocumentDate is not null),
      (SearchFilterKind.Due, values.DueDate is not null),
      (SearchFilterKind.Expires, values.ExpiresDate is not null),
    })
    {
      if (isSet)
      {
        Filters.MarkUsed(kind);
      }
    }

    foreach (SearchResultItem row in Results.Where(r => r.BundleId == saved.BundleId))
    {
      row.ApplyHit(hit => hit with
      {
        DocumentType = values.DocumentType is { } type ? new HitDocumentType(type.Id, type.Name) : null,
        Status = values.Status is { } status ? new HitStatus(status.Id, status.Name, status.Category) : null,
        AssignedTo = values.AssignedTo is { } assignee ? new HitAssignee(assignee.Id, assignee.Kind, assignee.DisplayName) : null,
        DocumentDate = values.DocumentDate,
        DueDate = values.DueDate,
        ExpiresDate = values.ExpiresDate,
      });
    }

    if (Preview.BundleId == saved.BundleId)
    {
      Preview.RefreshFacts();
    }
  }

  /// <summary>How the results are shown. A change keeps the results, ticks and selection, runs no search and is saved.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsListView), nameof(IsTableView), nameof(IsGridView))]
  public partial ResultView ResultView { get; set; }

  /// <summary><c>true</c> in the list view.</summary>
  public bool IsListView => ResultView == ResultView.List;

  /// <summary><c>true</c> in the table view.</summary>
  public bool IsTableView => ResultView == ResultView.Table;

  /// <summary><c>true</c> in the grid view.</summary>
  public bool IsGridView => ResultView == ResultView.Grid;

  /// <summary>The results loaded so far.</summary>
  public ObservableCollection<SearchResultItem> Results { get; } = [];

  /// <summary>The selected result, shown in the preview; <c>null</c> for none.</summary>
  [ObservableProperty]
  public partial SearchResultItem? SelectedResult { get; set; }

  /// <summary>The preview pane.</summary>
  public PreviewViewModel Preview { get; }

  /// <summary>The selection bar's Tag and Set type (POC-5).</summary>
  public BulkEditViewModel Bulk { get; }

  /// <summary>The tag picker of one result (T, UI-31).</summary>
  public ResultTaggingViewModel Tagging { get; }

  /// <summary>The ticked results (UI-26), in list order.</summary>
  public IReadOnlyList<SearchResultItem> SelectedItems => Results.Where(r => r.IsSelected).ToList();

  /// <summary>How many results are ticked.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectionText))]
  public partial int SelectionCount { get; private set; }

  /// <summary><c>true</c> while any result is ticked: the selection bar shows.</summary>
  public bool HasSelection => SelectionCount > 0;

  /// <summary>"3 selected".</summary>
  public string SelectionText => string.Format(CultureInfo.InvariantCulture, "{0} selected", SelectionCount);

  /// <summary>Why the last tick was refused (<see cref="SelectionLimitMessage"/>), or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSelectionNote))]
  public partial string? SelectionNote { get; private set; }

  /// <summary><c>true</c> when <see cref="SelectionNote"/> is set.</summary>
  public bool HasSelectionNote => SelectionNote is not null;

  /// <summary>
  /// Ticks or unticks a result (its check box, or Space on the focused row). With <paramref name="extendRange"/>
  /// (Shift+click) every result from the last one clicked to this one gets this one's new state. Never more than
  /// <see cref="MaxSelection"/> are ticked: a tick past it is refused with <see cref="SelectionLimitMessage"/>.
  /// </summary>
  /// <param name="item">The result.</param>
  /// <param name="extendRange">Whether to tick the range from the last clicked result.</param>
  /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
  public void ToggleSelection(SearchResultItem item, bool extendRange)
  {
    ArgumentNullException.ThrowIfNull(item);
    int index = Results.IndexOf(item);
    if (index < 0)
    {
      return;
    }

    bool select = !item.IsSelected;
    int anchor = extendRange && _selectionAnchor is not null ? Results.IndexOf(_selectionAnchor) : -1;
    List<SearchResultItem> range = anchor < 0
      ? [item]
      : Results.Skip(Math.Min(anchor, index)).Take(Math.Abs(index - anchor) + 1).ToList();
    if (anchor >= 0)
    {
      select = _selectionAnchor?.IsSelected ?? select;
    }

    SelectionNote = null;
    if (select && SelectionCount + range.Count(r => !r.IsSelected) > MaxSelection)
    {
      SelectionNote = SelectionLimitMessage;
      return;
    }

    foreach (SearchResultItem row in range)
    {
      row.IsSelected = select;
    }

    _selectionAnchor = item;
    SelectionCount = Results.Count(r => r.IsSelected);
    if (SelectionCount == 0)
    {
      Bulk.Reset();
    }
  }

  /// <summary>A row's check box was clicked.</summary>
  [RelayCommand]
  private void ToggleResultSelection(SearchResultItem? item)
  {
    if (item is not null)
    {
      ToggleSelection(item, extendRange: false);
    }
  }

  /// <summary>
  /// Ticks every loaded result (Ctrl+A, UI-31): from the first, up to <see cref="MaxSelection"/>, with
  /// <see cref="SelectionLimitMessage"/> when there are more.
  /// </summary>
  [RelayCommand]
  private void SelectAll()
  {
    if (Results.Count == 0)
    {
      return;
    }

    for (int i = 0; i < Results.Count; i++)
    {
      Results[i].IsSelected = i < MaxSelection;
    }

    _selectionAnchor = Results[0];
    SelectionCount = Math.Min(Results.Count, MaxSelection);
    SelectionNote = Results.Count > MaxSelection ? SelectionLimitMessage : null;
  }

  /// <summary>The results the keys act on (UI-31): the ticked ones, or the focused one when none is ticked.</summary>
  /// <param name="focused">The focused result, or <c>null</c>.</param>
  public IReadOnlyList<SearchResultItem> TargetsOf(SearchResultItem? focused) =>
    HasSelection ? SelectedItems : focused is null ? [] : [focused];

  /// <summary>T: opens the bulk Tag list for the ticked results, or the tag picker of the focused one (UI-31).</summary>
  /// <param name="focused">The focused result.</param>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task TagTargetsAsync(SearchResultItem? focused) =>
    HasSelection ? Bulk.OpenTagPopupCommand.ExecuteAsync(null) : Tagging.OpenCommand.ExecuteAsync(focused);

  /// <summary>Y: opens the type list for the ticked results, or for the focused one (UI-31).</summary>
  /// <param name="focused">The focused result.</param>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task SetTypeOfTargetsAsync(SearchResultItem? focused) => Bulk.OpenTypePopupForAsync(TargetsOf(focused));

  /// <summary>S: opens the status list for the ticked results, or for the focused one (WORK-1).</summary>
  /// <param name="focused">The focused result.</param>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task SetStatusOfTargetsAsync(SearchResultItem? focused) => Bulk.OpenStatusPopupForAsync(TargetsOf(focused));

  /// <summary>Shift+T: adds the last used tag to the ticked results, or to the focused one (UI-31).</summary>
  /// <param name="focused">The focused result.</param>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task AddLastTagAsync(SearchResultItem? focused) => Bulk.AddLastTagAsync(TargetsOf(focused));

  /// <summary>Clear selection: unticks every result.</summary>
  [RelayCommand]
  private void ClearSelection()
  {
    foreach (SearchResultItem row in Results.Where(r => r.IsSelected))
    {
      row.IsSelected = false;
    }

    _selectionAnchor = null;
    SelectionCount = 0;
    SelectionNote = null;
    Tagging.Close();
    Bulk.Reset();
  }

  /// <summary>Fetches the thumbnails of the rows on screen.</summary>
  public ResultThumbnailLoader Thumbnails { get; }

  /// <summary>The counts of the shown search (POC-6), kept until the next answer arrives; <c>null</c> before the first and after a failure.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasFacets))]
  public partial SearchFacets? Facets { get; private set; }

  /// <summary><c>true</c> while counts are shown.</summary>
  public bool HasFacets => Facets is not null;

  /// <summary>Why the last facets request failed (the panel then says "Counts unavailable"), or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasFacetsError))]
  public partial string? FacetsError { get; private set; }

  /// <summary><c>true</c> when <see cref="FacetsError"/> is set.</summary>
  public bool HasFacetsError => FacetsError is not null;

  /// <summary>The panel's line when the counts failed.</summary>
  public const string CountsUnavailableText = "Counts unavailable";

  /// <summary>The facets request last started, until it has answered; for tests.</summary>
  public Task PendingFacets { get; private set; } = Task.CompletedTask;

  /// <summary>The search a filter change scheduled, until it has run; for tests.</summary>
  public Task PendingFilterApply { get; private set; } = Task.CompletedTask;

  /// <summary>How many bundles match in all.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ResultSummary))]
  public partial long Total { get; private set; }

  /// <summary><c>true</c> while the first page of a search is loading.</summary>
  [ObservableProperty]
  public partial bool IsSearching { get; private set; }

  /// <summary><c>true</c> while a further page is loading.</summary>
  [ObservableProperty]
  public partial bool IsLoadingMore { get; private set; }

  /// <summary>Why the last search or load failed, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSearchError))]
  public partial string? SearchError { get; private set; }

  /// <summary><c>true</c> when <see cref="SearchError"/> is set.</summary>
  public bool HasSearchError => SearchError is not null;

  /// <summary>
  /// "No documents found.", "1 document" or "1,284 documents"; <c>null</c> until a search has answered.
  /// </summary>
  public string? ResultSummary => _hasResults ? Summarize(Results.Count, Total) : null;

  /// <summary>
  /// "first 10,000 can be browsed" (UI-35) as soon as more documents match than the list loads; otherwise <c>null</c>.
  /// See <see cref="DescribeResultLimit"/>.
  /// </summary>
  public string? ResultLimitHint => _hasResults ? DescribeResultLimit(Total) : null;

  /// <summary>
  /// What the strip below the list says once the list has ended before the last match (UI-35); otherwise <c>null</c>.
  /// See <see cref="DescribeResultLimitReached"/>.
  /// </summary>
  public string? ResultLimitMessage => _hasResults ? DescribeResultLimitReached(Results.Count, Total) : null;

  /// <summary>
  /// How long the shown answer's first page took (UI-47); <c>null</c> until a search has answered. The filter counts' time is
  /// added when they have answered; loading more results changes nothing.
  /// </summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(SearchTimeText), nameof(SearchTimeDetails))]
  public partial SearchTimings? Timings { get; private set; }

  /// <summary>
  /// How long the person waited for the results, "0.21 s" (UI-18, UI-47); <c>null</c> until a search has answered. See
  /// <see cref="DescribeSearchTime"/>.
  /// </summary>
  public string? SearchTimeText => Timings is { } timings ? DescribeSearchTime(timings.TotalMs) : null;

  /// <summary>What <see cref="SearchTimeText"/> is made of, line by line, for its tooltip and screen readers.</summary>
  public string? SearchTimeDetails => Timings?.Describe();

  /// <summary>The query of the shown answer (a document opened from it starts find with it); empty while none has answered.</summary>
  public string AnsweredQuery => _hasResults ? _currentQuery : string.Empty;

  /// <summary>Returns the results header's second part: how long the search took, "0.21 s", or "&lt; 0.01 s" below 10 ms.</summary>
  /// <param name="milliseconds">How long the search took, in milliseconds.</param>
  public static string DescribeSearchTime(long milliseconds) =>
    milliseconds < 10 ? "< 0.01 s" : string.Format(CultureInfo.InvariantCulture, "{0:0.00} s", milliseconds / 1000.0);

  /// <summary><c>true</c> once a search has answered and the list shows its results.</summary>
  public bool HasAnswered => _hasResults;

  /// <summary>The search tab's title (DOCK-1): see <see cref="DescribeTab"/>.</summary>
  public string TabTitle => DescribeTab(_hasResults ? _currentQuery : null, Total);

  /// <summary>
  /// Returns the search tab's title: the answered query in quotes with the number of documents, e.g.
  /// <c>"harbor street" · 1,284</c>, or "Search" while no query has answered (a blank query lists
  /// every document, so it reads "Search" too).
  /// </summary>
  /// <param name="answeredQuery">The query of the shown answer, or <c>null</c> while none has answered.</param>
  /// <param name="total">How many documents match.</param>
  public static string DescribeTab(string? answeredQuery, long total) =>
    string.IsNullOrWhiteSpace(answeredQuery)
      ? "Search"
      : string.Format(CultureInfo.InvariantCulture, "{0}{1}{0} · {2:N0}", '"', answeredQuery.Trim(), total);

  /// <summary><c>true</c> when a search has answered with no results.</summary>
  public bool IsEmptyResult => _hasResults && Results.Count == 0;

  /// <summary>
  /// Returns the results header: "No documents found.", "1 document" or "1,284 documents".
  /// </summary>
  /// <param name="shown">How many results are loaded.</param>
  /// <param name="total">How many match in all.</param>
  public static string Summarize(int shown, long total)
  {
    if (shown == 0 && total == 0)
    {
      return "No documents found.";
    }

    return total == 1
      ? "1 document"
      : string.Format(CultureInfo.InvariantCulture, "{0:N0} documents", total);
  }

  /// <summary>
  /// Returns the header's hint "first 10,000 can be browsed" when more than <see cref="MaxResults"/> documents match,
  /// or <c>null</c>.
  /// </summary>
  /// <param name="total">How many match in all.</param>
  public static string? DescribeResultLimit(long total) =>
    total > MaxResults
      ? string.Format(CultureInfo.InvariantCulture, "first {0:N0} can be browsed", MaxResults)
      : null;

  /// <summary>
  /// Returns the message for the end of the list, "Showing the first 10,000 of 48,210 documents. Narrow your search or
  /// change the sort to see others.", once <see cref="MaxResults"/> are loaded and more match; or <c>null</c>.
  /// </summary>
  /// <param name="shown">How many results are loaded.</param>
  /// <param name="total">How many match in all.</param>
  public static string? DescribeResultLimitReached(int shown, long total) =>
    shown >= MaxResults && total > shown
      ? string.Format(
        CultureInfo.InvariantCulture,
        "Showing the first {0:N0} of {1:N0} documents. Narrow your search or change the sort to see others.",
        shown,
        total)
      : null;

  /// <summary>Cancels everything still loading.</summary>
  public void Dispose()
  {
    _generation++;
    CancelLoadMore();
    CancelFacets();
    _filterDebounce?.Cancel();
    _filterDebounce?.Dispose();
    _filterDebounce = null;
    Thumbnails.Dispose();
    Preview.Dispose();
  }

  /// <summary>
  /// A row (or an entry of the preview's Hits tab) came on screen: fetches its thumbnail (see
  /// <see cref="ResultThumbnailLoader.Show"/>). The table's rows show a file type icon instead, so they fetch nothing.
  /// </summary>
  public void ShowThumbnail(IThumbnailTarget item)
  {
    if (ResultView == ResultView.Table && item is SearchResultItem)
    {
      return;
    }

    Thumbnails.Show(item);
  }

  /// <summary>A row (or an entry of the preview's Hits tab) left the screen: lets go of its thumbnail (see <see cref="ResultThumbnailLoader.Hide"/>).</summary>
  public void HideThumbnail(IThumbnailTarget item) => Thumbnails.Hide(item);

  /// <summary>
  /// Empties the query, the results, the preview and any error, forgets the cached thumbnails, and
  /// drops answers still on their way.
  /// </summary>
  public void Clear()
  {
    _generation++;
    SearchCommand.Cancel();
    RefreshCommand.Cancel();
    CancelLoadMore();
    _filterDebounce?.Cancel();
    Thumbnails.ResetAndClearCache();
    SelectedResult = null;
    Preview.Close();
    ClearSelection();
    Query = string.Empty;
    _currentQuery = string.Empty;
    _currentFilters = SearchFilters.None;
    Results.Clear();
    _hasResults = false;
    SetHasSearched(false);
    Total = 0;
    Timings = null;
    SearchError = null;
    IsSearching = false;
    IsLoadingMore = false;
    CancelFacets();
    _facetsKey = null;
    Facets = null;
    FacetsError = null;
    Filters.ApplyFacets(null);
    ApplyDefaultSort();
    NotifyResultState();
  }

  /// <summary>
  /// <c>true</c> while the search is too narrow for its preview (UI-19): selecting a result doesn't
  /// open the preview (a document beside the search shows it instead). Turned off again, the selected
  /// result's preview opens.
  /// </summary>
  [ObservableProperty]
  public partial bool IsPreviewSuppressed { get; set; }

  partial void OnIsPreviewSuppressedChanged(bool value) => OnSelectedResultChanged(SelectedResult);

  partial void OnSelectedResultChanged(SearchResultItem? value)
  {
    if (value is null || IsPreviewSuppressed)
    {
      Preview.Close();
      return;
    }

    byte[]? placeholder = Thumbnails.TryGetCached(value.SheetId, out byte[] image) ? image : null;
    _ = Preview.ShowAsync(value, placeholder);
  }

  partial void OnSelectedSortFieldChanged(SearchSortField value)
  {
    if (_settingSort)
    {
      return;
    }

    // A field chosen in the box starts in its own direction.
    SetSort(value, SearchSortFieldOption.For(value).DefaultDescending);
  }

  partial void OnResultViewChanged(ResultView value)
  {
    if (!_preferencesLoaded)
    {
      return;
    }

    _preferences.Update(p => p with { View = value });
  }

  // Another screen changed the preferences (PREF-1): the view follows, and a new default sort applies at once.
  private void OnPreferencesChanged(object? sender, LocalPreferencesChangedEventArgs e)
  {
    if (e.Current.View != e.Previous.View)
    {
      ResultView = e.Current.View;
    }

    if (e.Current.DefaultSortField != e.Previous.DefaultSortField || e.Current.DefaultSortDescending != e.Previous.DefaultSortDescending)
    {
      SetSort(e.Current.DefaultSortField, e.Current.DefaultSortDescending);
    }
  }

  // The person's default sort, without searching (no results are shown when it runs).
  private void ApplyDefaultSort()
  {
    LocalPreferences current = _preferences.Current;
    SetSort(current.DefaultSortField, current.DefaultSortDescending);
  }

  /// <summary>Shows the results as a list.</summary>
  [RelayCommand]
  private void ShowList() => ResultView = ResultView.List;

  /// <summary>Shows the results as a table.</summary>
  [RelayCommand]
  private void ShowTable() => ResultView = ResultView.Table;

  /// <summary>Shows the results as a grid of thumbnails.</summary>
  [RelayCommand]
  private void ShowGrid() => ResultView = ResultView.Grid;

  /// <summary>Reverses the direction of the current sort and searches again once; nothing for relevance.</summary>
  [RelayCommand(CanExecute = nameof(CanReverseSort))]
  private void ReverseSort() => SetSort(SelectedSortField, !IsSortDescending);

  /// <summary>
  /// A table header was clicked: on the column the results are sorted by it reverses the direction, on another it
  /// sorts by that column in its default direction. Searches again once.
  /// </summary>
  [RelayCommand]
  private void SortByColumn(SearchSortField field)
  {
    bool descending = field == SelectedSortField ? !IsSortDescending : SearchSortFieldOption.For(field).DefaultDescending;
    SetSort(field, descending);
  }

  // Sets the field and the direction together and runs one search, once a search has answered.
  private void SetSort(SearchSortField field, bool descending)
  {
    bool direction = field != SearchSortField.Relevance && descending;
    SearchSort sort = SearchSortMapping.ToSort(field, direction);
    bool changed = sort != _appliedSort;
    _appliedSort = sort;
    _settingSort = true;
    try
    {
      SelectedSortField = field;
      IsSortDescending = direction;
    }
    finally
    {
      _settingSort = false;
    }

    RefreshSortState();
    if (changed && _hasResults)
    {
      _sortChanged = true;
      SearchCommand.Execute(null);
    }
  }

  private void RefreshSortState()
  {
    foreach (SortColumnHeader header in new[] { TypeHeader, NumberHeader, TitleHeader, PagesHeader, AuthorHeader, UploadedHeader, DueHeader, DocumentDateHeader })
    {
      header.Update(SelectedSortField, IsSortDescending);
    }

    RefreshSortOptions();
    OnPropertyChanged(nameof(CanReverseSort));
    OnPropertyChanged(nameof(SortDescription));
    OnPropertyChanged(nameof(ReverseSortLabel));
    OnPropertyChanged(nameof(CurrentSort));
    ReverseSortCommand.NotifyCanExecuteChanged();
  }

  private void OnFiltersAppliesAtOnce(object? sender, EventArgs e)
  {
    if (_suppressFilterApply || !_hasResults)
    {
      return;
    }

    _filterDebounce?.Cancel();
    _filterDebounce?.Dispose();
    _filterDebounce = new CancellationTokenSource();
    PendingFilterApply = ApplyFiltersAfterDelayAsync(_filterDebounce.Token);
  }

  private async Task ApplyFiltersAfterDelayAsync(CancellationToken ct)
  {
    try
    {
      await Task.Delay(FilterDebounce, _timeProvider, ct);
    }
    catch (OperationCanceledException)
    {
      // Another click came first; its own delay runs the search.
      return;
    }

    await SearchCommand.ExecuteAsync(null);
  }

  private void RefreshFilterChips()
  {
    IReadOnlyList<SearchFilterChip> chips = SearchFilterChips.For(Filters).Where(c => !QuickFilters.Shows(c.Kind)).ToList();
    if (chips.SequenceEqual(FilterChips))
    {
      return;
    }

    FilterChips.Clear();
    foreach (SearchFilterChip chip in chips)
    {
      FilterChips.Add(chip);
    }

    OnPropertyChanged(nameof(HasFilterChips));
  }

  // Runs the search after changing filters without the change scheduling a second one.
  private async Task ChangeFiltersAndSearchAsync(Action change)
  {
    _suppressFilterApply = true;
    try
    {
      _filterDebounce?.Cancel();
      change();
    }
    finally
    {
      _suppressFilterApply = false;
    }

    if (_hasResults)
    {
      await SearchCommand.ExecuteAsync(null);
    }
  }

  private DateOnly Today => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

  private void NotifyResultState()
  {
    OnPropertyChanged(nameof(ResultSummary));
    OnPropertyChanged(nameof(ResultLimitHint));
    OnPropertyChanged(nameof(ResultLimitMessage));
    OnPropertyChanged(nameof(HasAnswered));
    OnPropertyChanged(nameof(IsEmptyResult));
    OnPropertyChanged(nameof(TabTitle));
    OnPropertyChanged(nameof(AnsweredQuery));
  }

  // Concurrent runs are allowed: a new search starts at once and the older one is dropped.
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task SearchAsync(CancellationToken ct)
  {
    RefreshCommand.Cancel();
    return RunSearchAsync(Query?.Trim() ?? string.Empty, keepSelected: null, ct);
  }

  /// <summary>
  /// Runs the last search again (UI-43), so documents added or changed since show up: its query, not text typed in the
  /// box since, with the panel's filters and the current sort. The selected document stays selected when it is on the
  /// first page of the new answer. Also retries a search that failed.
  /// </summary>
  [RelayCommand(CanExecute = nameof(CanRefresh))]
  private Task RefreshAsync(CancellationToken ct)
  {
    SearchCommand.Cancel();
    RefreshUsedFilters();
    return RunSearchAsync(_currentQuery, SelectedResult?.BundleId, ct);
  }

  private bool CanRefresh() => _hasSearched;

  private void SetHasSearched(bool value)
  {
    _hasSearched = value;
    RefreshCommand.NotifyCanExecuteChanged();
  }

  // keepSelected: the document to select again when the first page still has it.
  private async Task RunSearchAsync(string query, Guid? keepSelected, CancellationToken ct)
  {
    _filterDebounce?.Cancel();
    bool sortChanged = _sortChanged;
    _sortChanged = false;
    if (!Filters.TryBuild(Today, out SearchFilters filters, out string? filterError))
    {
      // Nothing is sent; the list stays as it was.
      SearchError = filterError;
      return;
    }

    // A sort change with the same query and filters keeps the counts; anything else asks again once the page answers.
    bool askFacets = !sortChanged || FacetsKey(query, filters) != _facetsKey;
    if (askFacets)
    {
      CancelFacets();
    }

    int generation = ++_generation;
    CancelLoadMore();
    SetHasSearched(true);
    _currentQuery = query;
    _currentFilters = filters;
    _currentSort = CurrentSort;
    Filters.MarkApplied();
    Thumbnails.Reset();
    SelectedResult = null;

    // A new query, filter or sort starts a new list: the selection is cleared (UI-26).
    ClearSelection();
    Results.Clear();
    _hasResults = false;
    Total = 0;
    Timings = null;
    SearchError = null;
    IsLoadingMore = false;
    IsSearching = true;
    NotifyResultState();
    try
    {
      long started = _timeProvider.GetTimestamp();
      SearchPage page = await _apiClient.SearchAsync(_currentQuery, filters, _currentSort, 0, PageSize, ct);
      long totalMs = MillisecondsSince(started);
      if (generation != _generation)
      {
        return;
      }

      Append(page);
      Timings = new SearchTimings(totalMs, page.ServerMs, page.IndexRoundTripMs, page.TookMs);
      IsSearching = false;
      if (keepSelected is Guid bundleId)
      {
        SelectedResult = Results.FirstOrDefault(r => r.BundleId == bundleId);
      }

      if (askFacets)
      {
        PendingFacets = LoadFacetsAsync(_currentQuery, filters);
      }
    }
    catch (ScriniumApiException ex) when (generation == _generation)
    {
      SearchError = ex.Message;
    }
    catch (ScriniumApiException)
    {
      // A newer search or Clear has replaced this one; its error doesn't matter.
    }
    catch (OperationCanceledException)
    {
      // Replaced by a newer search or by Clear. Or the command ran again with a filter error: the toolkit cancels
      // this run then too, without a new generation, and the filter error is what the user sees.
    }
    finally
    {
      if (generation == _generation)
      {
        IsSearching = false;
      }
    }
  }

  /// <summary>
  /// An uploads histogram bar was clicked: the Uploaded range becomes the bar's period (the preset is cleared and the
  /// range pickers open), and the search runs again.
  /// </summary>
  [RelayCommand]
  private Task SelectUploadBarAsync(UploadHistogramBar? bar)
  {
    if (bar is null)
    {
      return Task.CompletedTask;
    }

    (DateOnly from, DateOnly to) = UploadHistogramBar.Range(bar.Start, bar.Period);
    return ChangeFiltersAndSearchAsync(() => Filters.SetUploadedRange(from, to));
  }

  // Asks for the counts of this query and filters (POC-6, choice 7). The shown counts stay until the answer arrives; an
  // answer for an older request is dropped. On failure the counts are hidden and the panel says why; filters keep working.
  private async Task LoadFacetsAsync(string query, SearchFilters filters)
  {
    CancelFacets();
    CancellationTokenSource cancel = new();
    _facetsCancel = cancel;
    int generation = ++_facetsGeneration;
    SearchTimings? timings = Timings;
    long started = _timeProvider.GetTimestamp();
    _facetsKey = FacetsKey(query, filters);
    try
    {
      SearchFacets facets = await _apiClient.GetSearchFacetsAsync(query, filters, new FacetLimits(Filters.TagLimit, Filters.UploaderLimit, Filters.AuthorLimit, Filters.AssignedTo.Limit), cancel.Token);
      if (generation != _facetsGeneration)
      {
        return;
      }

      // Not when a sort change has searched again meanwhile, nor for counts asked for again ("Show all").
      if (timings is { FilterCountsMs: null } && ReferenceEquals(timings, Timings))
      {
        Timings = timings with { FilterCountsMs = MillisecondsSince(started) };
      }

      Facets = facets;
      FacetsError = null;
      Filters.ApplyFacets(facets);
    }
    catch (ScriniumApiException ex) when (generation == _facetsGeneration)
    {
      Facets = null;
      FacetsError = ex.Message;
      Filters.ApplyFacets(null);
    }
    catch (ScriniumApiException)
    {
      // A newer request has replaced this one; its error doesn't matter.
    }
    catch (OperationCanceledException)
    {
      // Replaced by a newer search or by Clear.
    }
    finally
    {
      if (ReferenceEquals(_facetsCancel, cancel))
      {
        _facetsCancel = null;
      }

      cancel.Dispose();
    }
  }

  private long MillisecondsSince(long started) => (long)Math.Round(_timeProvider.GetElapsedTime(started).TotalMilliseconds);

  // Cancels the facets request in flight and drops its answer.
  private void CancelFacets()
  {
    _facetsGeneration++;
    _facetsCancel?.Cancel();
    _facetsCancel = null;
  }

  private static string FacetsKey(string query, SearchFilters filters) =>
    query + "\n" + System.Text.Json.JsonSerializer.Serialize(filters);

  /// <summary>Empties the filter panel, and searches again when a search has already answered.</summary>
  [RelayCommand]
  private Task ClearFiltersAsync() => ChangeFiltersAndSearchAsync(Filters.Clear);

  /// <summary>
  /// Adds the clicked tag chip's tag to the filter and searches again (POC-5); a chip clicked on a result row
  /// doesn't open the document.
  /// </summary>
  [RelayCommand]
  private Task FilterByTagAsync(TagChipItem? tag) =>
    tag is null ? Task.CompletedTask : ChangeFiltersAndSearchAsync(() => Filters.AddTagFilter(tag.Id, tag.Name, tag.Swatch.Name));

  /// <summary>Adds a clicked document type, author or uploader to its filter and searches again (UI-46); the row isn't selected or opened.</summary>
  [RelayCommand]
  private Task FilterByAsync(FilterLink? link) =>
    link is null ? Task.CompletedTask : ChangeFiltersAndSearchAsync(() => Filters.AddFilter(link));

  /// <summary>Empties a quick filter button's filter (its ×, UI-46), and searches again when a search has already answered.</summary>
  [RelayCommand]
  private Task ClearQuickFilterAsync(QuickFilterViewModel? button) =>
    button is null ? Task.CompletedTask : ChangeFiltersAndSearchAsync(() =>
    {
      foreach (SearchFilterKind kind in button.Kinds)
      {
        Filters.Remove(kind);
      }
    });

  /// <summary>
  /// Adds a value clicked in an open document to its filter and searches, whether or not a search has answered yet (UI-46).
  /// </summary>
  /// <param name="link">The value.</param>
  /// <exception cref="ArgumentNullException"><paramref name="link"/> is null.</exception>
  public async Task ShowFilteredByAsync(FilterLink link)
  {
    ArgumentNullException.ThrowIfNull(link);
    await ChangeFiltersAndSearchAsync(() => Filters.AddFilter(link));
    if (!_hasResults)
    {
      await SearchCommand.ExecuteAsync(null);
    }
  }

  /// <summary>
  /// Adds a tag to the filter and searches, whether or not a search has answered yet: a tag chip clicked in a
  /// document's inspector opens Search filtered by it (POC-5).
  /// </summary>
  /// <param name="tag">The tag.</param>
  /// <exception cref="ArgumentNullException"><paramref name="tag"/> is null.</exception>
  public async Task ShowTagAsync(TagChipItem tag)
  {
    ArgumentNullException.ThrowIfNull(tag);
    await ChangeFiltersAndSearchAsync(() => Filters.AddTagFilter(tag.Id, tag.Name, tag.Swatch.Name));
    if (!_hasResults)
    {
      await SearchCommand.ExecuteAsync(null);
    }
  }

  /// <summary>
  /// Starts over with only the given filters (UI-23a): empties the query and every filter, sets the new ones and
  /// searches once, also when no search has run yet.
  /// </summary>
  /// <param name="setFilters">Sets the filters on the emptied panel.</param>
  /// <exception cref="ArgumentNullException"><paramref name="setFilters"/> is null.</exception>
  public async Task ShowFilteredAsync(Action<SearchFiltersViewModel> setFilters)
  {
    ArgumentNullException.ThrowIfNull(setFilters);
    _suppressFilterApply = true;
    try
    {
      _filterDebounce?.Cancel();
      Query = string.Empty;
      Filters.Clear();
      setFilters(Filters);
    }
    finally
    {
      _suppressFilterApply = false;
    }

    await SearchCommand.ExecuteAsync(null);
  }

  // Opening the panel refreshes the tag and type lists, at most once a minute (MetadataLists.RefreshInterval).
  private void OnFiltersPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SidePanelState.IsOpen) && Filters.Panel.IsOpen)
    {
      PendingListRefresh = Lists.RefreshAsync();
    }
  }

  /// <summary>The list refresh that opening the filter panel started; for tests.</summary>
  public Task PendingListRefresh { get; private set; } = Task.CompletedTask;

  /// <summary>Empties the chip's filter, and searches again when a search has already answered.</summary>
  [RelayCommand]
  private Task RemoveFilterChipAsync(SearchFilterChip? chip) =>
    chip is null ? Task.CompletedTask : ChangeFiltersAndSearchAsync(() => Filters.Remove(chip.Kind));

  /// <summary>
  /// Searches again when a text filter changed since the last search and a search has answered
  /// (a text box lost focus).
  /// </summary>
  [RelayCommand]
  private async Task ApplyTextFiltersAsync()
  {
    if (_hasResults && Filters.HasPendingTextChanges)
    {
      await SearchCommand.ExecuteAsync(null);
    }
  }

  /// <summary>Closes the preview and clears the selection.</summary>
  [RelayCommand]
  private void ClosePreview() => SelectedResult = null;

  // Runs on every scroll step near the end of the list; IsLoadingMore keeps two page loads from overlapping. No
  // CancellationToken on purpose: the toolkit cancels the previous run's token whenever the command runs again, so the
  // next scroll step would cancel the page on its way.
  [RelayCommand(AllowConcurrentExecutions = true)]
  private async Task LoadMoreAsync()
  {
    int offset = Results.Count;
    if (!_hasResults || IsSearching || IsLoadingMore || offset >= Total || offset >= MaxResults)
    {
      return;
    }

    // A short page can leave the count between page boundaries; the last page then asks only for what is left.
    int limit = Math.Min(PageSize, MaxResults - offset);
    int generation = _generation;
    CancellationTokenSource cancel = new();
    _loadMoreCancel = cancel;
    SearchError = null;
    IsLoadingMore = true;
    try
    {
      SearchPage page = await _apiClient.SearchAsync(_currentQuery, _currentFilters, _currentSort, offset, limit, cancel.Token);
      if (generation != _generation)
      {
        return;
      }

      Append(page);
      IsLoadingMore = false;
    }
    catch (ScriniumApiException ex) when (generation == _generation)
    {
      SearchError = ex.Message;
    }
    catch (ScriniumApiException)
    {
      // A newer search or Clear has replaced the list; its error doesn't matter.
    }
    catch (OperationCanceledException) when (generation != _generation)
    {
      // Replaced by a newer search or by Clear.
    }
    finally
    {
      if (generation == _generation)
      {
        IsLoadingMore = false;
      }

      if (ReferenceEquals(_loadMoreCancel, cancel))
      {
        _loadMoreCancel = null;
      }

      cancel.Dispose();
    }
  }

  // Cancels the next page in flight. Callers bump _generation first, so its answer is dropped.
  private void CancelLoadMore()
  {
    CancellationTokenSource? cancel = _loadMoreCancel;
    _loadMoreCancel = null;
    cancel?.Cancel();
  }

  private void Append(SearchPage page)
  {
    TimeZoneInfo zone = _timeProvider.LocalTimeZone;
    foreach (SearchHit hit in page.Hits)
    {
      Results.Add(SearchResultItem.From(hit, zone, showMatchingPages: _currentQuery.Length > 0, Lists.AccessTip));
    }

    // An empty page means fewer results exist than the total said (documents were removed): stop loading.
    Total = page.Hits.Count == 0 ? Results.Count : Math.Max(page.Total, Results.Count);
    _hasResults = true;
    NotifyResultState();
  }
}