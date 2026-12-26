using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Home;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Home (UI-23a): key figures, documents added per week by type, the newest documents and the user's uploads. Every
/// part loads and fails by itself. An answer is kept for <see cref="CacheTime"/>, so showing Home again asks for
/// nothing; F5 and a finished upload load it again. While one of the listed uploads is in progress and Home is shown,
/// the uploads refresh like the Processing screen, and the rest follows once a finished one is searchable.
/// </summary>
public sealed partial class HomeViewModel : ObservableObject, IDisposable
{
  /// <summary>How long Home keeps its answers.</summary>
  public static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);

  /// <summary>How long a finished upload waits for others before Home loads again.</summary>
  public static readonly TimeSpan ReloadDelay = TimeSpan.FromSeconds(1);

  /// <summary>The most requests at once.</summary>
  public const int Concurrency = 4;

  /// <summary>How many documents Recently added shows.</summary>
  public const int RecentCount = 6;

  /// <summary>How many uploads Your uploads shows.</summary>
  public const int UploadCount = 5;

  private readonly IScriniumApiClient _apiClient;
  private readonly IAuthenticationService _authentication;
  private readonly MetadataLists _lists;
  private readonly TimeProvider _timeProvider;
  private readonly TypeColorSlots _colors = new();
  private readonly SemaphoreSlim _requests = new(Concurrency, Concurrency);

  // Cancelled and replaced by every load and by Clear, so nothing of an older one is shown.
  private CancellationTokenSource _load = new();
  private CancellationTokenSource? _polling;
  private DateTimeOffset? _loadedAt;
  private Guid? _callerId;

  // The chart's last answers, to name its types again when the lists arrive after them.
  private (DateOnly Today, FacetHistogram Totals, IReadOnlyList<(Guid TypeId, FacetHistogram Uploaded)> Types)? _weekly;

  public HomeViewModel(IScriniumApiClient apiClient, IAuthenticationService authentication, MetadataLists lists, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(authentication);
    ArgumentNullException.ThrowIfNull(lists);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _authentication = authentication;
    _lists = lists;
    _timeProvider = timeProvider;
    Thumbnails = new ResultThumbnailLoader(apiClient);

    RecentPart = new HomePart(() => LoadRecentAsync(_load.Token));
    ChartPart = new HomePart(() => LoadChartAsync(_load.Token));
    UploadsPart = new HomePart(RetryUploadsAsync);

    Visible = new HomeFigure("Documents you can see", "Filtered by your access", () => Search(new HomeSearch()), () => LoadRecentAsync(_load.Token));
    AddedThisWeek = new HomeFigure("Added this week", string.Empty, OpenThisWeek, () => LoadChartAsync(_load.Token));
    ProcessingNow = new HomeFigure("Processing now", "Uploads in progress", () => ShowUploads(UploadListFilter.InProgress), RetryUploadsAsync);
    RoutedToMe = new HomeFigure("Routed to me", "Waiting for your groups", () => Search(new HomeSearch(RoutedToMe: true)), () => LoadRoutedAsync(_load.Token)) { IsVisible = false };
    FailedUploads = new HomeFigure("Failed uploads", NoFailedNote, () => ShowUploads(UploadListFilter.Failed), RetryUploadsAsync);
    Figures = [Visible, AddedThisWeek, ProcessingNow, RoutedToMe, FailedUploads];
    _lists.Changed += OnListsChanged;
  }

  private const string NoFailedNote = "Nothing to retry";
  private const string FailedNote = "Open Processing to retry";

  /// <summary>Raised when a click opens a filtered search; the shell runs it.</summary>
  public event EventHandler<HomeSearch>? SearchRequested;

  /// <summary>Raised when a click opens the Processing screen at a tab.</summary>
  public event EventHandler<UploadListFilter>? ProcessingRequested;

  /// <summary>Raised when a recently added document is opened.</summary>
  public event EventHandler<SearchResultItem>? DocumentRequested;

  /// <summary>Raised when a finished upload's document is opened.</summary>
  public event EventHandler<UploadEntry>? UploadedDocumentRequested;

  /// <summary>The thumbnails of <see cref="Recent"/>.</summary>
  public ResultThumbnailLoader Thumbnails { get; }

  /// <summary>"Good morning, Alex".</summary>
  [ObservableProperty]
  public partial string Greeting { get; private set; } = string.Empty;

  /// <summary>The figures, in their order; some may be hidden.</summary>
  public IReadOnlyList<HomeFigure> Figures { get; }

  /// <summary>How many documents the user can see.</summary>
  public HomeFigure Visible { get; }

  /// <summary>How many were added this week.</summary>
  public HomeFigure AddedThisWeek { get; }

  /// <summary>Uploads in progress.</summary>
  public HomeFigure ProcessingNow { get; }

  /// <summary>Documents routed to the user; hidden without a routed Access tag.</summary>
  public HomeFigure RoutedToMe { get; }

  /// <summary>Uploads that failed.</summary>
  public HomeFigure FailedUploads { get; }

  /// <summary>How the newest documents stand.</summary>
  public HomePart RecentPart { get; }

  /// <summary>How the chart stands.</summary>
  public HomePart ChartPart { get; }

  /// <summary>How the uploads stand.</summary>
  public HomePart UploadsPart { get; }

  /// <summary>The newest documents.</summary>
  public ObservableCollection<SearchResultItem> Recent { get; } = [];

  /// <summary><c>true</c> when the user can see no document.</summary>
  public bool IsRecentEmpty => RecentPart.IsShown && Recent.Count == 0;

  /// <summary>The user's newest uploads.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsUploadsEmpty))]
  public partial IReadOnlyList<HomeUploadRow> Uploads { get; private set; } = [];

  /// <summary><c>true</c> when the user has uploaded nothing.</summary>
  public bool IsUploadsEmpty => UploadsPart.IsShown && Uploads.Count == 0;

  /// <summary>The chart's data, or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasChart), nameof(IsChartEmpty), nameof(ChartEmptyText), nameof(ChartTitle), nameof(ChartHint), nameof(IsUploadOffered))]
  public partial WeeklyTypeChart? Chart { get; private set; }

  /// <summary><c>true</c> when the chart has columns to draw.</summary>
  public bool HasChart => ChartPart.IsShown && Chart is { IsEmpty: false };

  /// <summary><c>true</c> when the chart loaded without a document in it.</summary>
  public bool IsChartEmpty => ChartPart.IsShown && Chart is { IsEmpty: true };

  /// <summary>What an empty chart says.</summary>
  public string ChartEmptyText => Visible.Value > 0 ? HomeText.NoRecentDocuments : HomeText.NoDocuments;

  /// <summary>Whether an empty chart offers Upload: the user can see no document at all.</summary>
  public bool IsUploadOffered => IsChartEmpty && Visible.Value is null or 0;

  /// <summary>The chart's heading.</summary>
  public string ChartTitle => Chart is { IsDaily: true } ? "Documents added per day" : "Documents added per week, by type";

  /// <summary>The line beside the heading.</summary>
  public string ChartHint => Chart is { IsDaily: true } ? "Last 28 days \u00b7 click a day to search it" : "Last 26 weeks \u00b7 click a segment to search it";

  /// <summary><c>true</c> while Home is shown and someone is signed in (set by the shell): loads it when its answers are too old.</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; }

  /// <summary>The load that showing Home, an upload or the lists started; for tests.</summary>
  public Task Pending { get; private set; } = Task.CompletedTask;

  /// <summary>Says who is signed in: for the greeting, and whose uploads "by you" counts.</summary>
  /// <param name="principalId">The user's principal id, or <c>null</c> while unknown.</param>
  /// <param name="name">Their name, or <c>null</c> while unknown.</param>
  public void SetCaller(Guid? principalId, string? name)
  {
    _callerName = name;
    UpdateGreeting();
    if (_callerId == principalId)
    {
      return;
    }

    _callerId = principalId;
    if (principalId is not null && _loadedAt is not null && _authentication.IsSignedIn)
    {
      // The profile came after the figures.
      Pending = LoadMineThisWeekAsync(_load.Token);
    }
  }

  private string? _callerName;

  partial void OnIsShownChanged(bool value)
  {
    CancelPolling();
    if (!value)
    {
      return;
    }

    UpdateGreeting();
    if (_loadedAt is not DateTimeOffset loaded || _timeProvider.GetUtcNow() - loaded >= CacheTime)
    {
      Pending = LoadAsync();
    }
    else if (_hasNewUpload)
    {
      Pending = RetryUploadsAsync();
    }
    else
    {
      PollUploads();
    }
  }

  private bool _hasNewUpload;

  /// <summary>An upload was accepted: Your uploads lists it now, or when Home is shown next.</summary>
  public void OnUploadAccepted()
  {
    _hasNewUpload = true;
    if (IsShown)
    {
      Pending = RetryUploadsAsync();
    }
  }

  /// <summary>Loads every part again (F5).</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task RefreshAsync() => LoadAsync();

  /// <summary>An upload finished: Home loads again now, or when it is shown next.</summary>
  public void OnUploadFinished()
  {
    _loadedAt = null;
    if (IsShown)
    {
      Pending = ReloadSoonAsync(_load.Token);
    }
  }

  private bool _reloadPlanned;

  // Several uploads often finish together; one load covers them.
  private async Task ReloadSoonAsync(CancellationToken ct)
  {
    if (_reloadPlanned)
    {
      return;
    }

    _reloadPlanned = true;
    try
    {
      await Task.Delay(ReloadDelay, _timeProvider, ct);
    }
    catch (OperationCanceledException)
    {
      // F5 has loaded everything meanwhile, or the user signed out.
      return;
    }
    finally
    {
      _reloadPlanned = false;
    }

    if (IsShown)
    {
      await LoadAsync();
    }
  }

  /// <summary>Forgets everything and drops what is on its way (sign-out).</summary>
  public void Clear()
  {
    IsShown = false;
    CancelPolling();
    ReplaceLoad();
    _loadedAt = null;
    _callerId = null;
    _callerName = null;
    _weekly = null;
    _colors.Clear();
    Thumbnails.ResetAndClearCache();
    Recent.Clear();
    Uploads = [];
    Chart = null;
    foreach (HomeFigure figure in Figures)
    {
      figure.Value = null;
      figure.HasFailed = false;
    }

    AddedThisWeek.Note = string.Empty;
    FailedUploads.Note = NoFailedNote;
    RoutedToMe.IsVisible = false;
    RecentPart.Reset();
    ChartPart.Reset();
    UploadsPart.Reset();
    Greeting = string.Empty;
    NotifyParts();
  }

  /// <summary>Stops everything.</summary>
  public void Dispose()
  {
    _lists.Changed -= OnListsChanged;
    CancelPolling();
    _load.Cancel();
    _load.Dispose();
    Thumbnails.Dispose();
    _requests.Dispose();
  }

  /// <summary>A click on a column's segment: its type in its week; "Other" and the daily chart give the period alone.</summary>
  /// <param name="series">The stack's index in <see cref="WeeklyTypeChart.Series"/>.</param>
  /// <param name="column">The column's index.</param>
  public void OpenSegment(int series, int column)
  {
    if (Chart is not { } chart || series < 0 || series >= chart.Series.Count || column < 0 || column >= chart.Starts.Count)
    {
      return;
    }

    (DateOnly from, DateOnly to) = chart.RangeOf(column);
    WeeklyTypeSeries clicked = chart.Series[series];
    Search(new HomeSearch(from, to, clicked.TypeId, clicked.TypeId is null ? null : clicked.Name));
  }

  /// <summary>"Show all" beside Recently added.</summary>
  [RelayCommand]
  private void ShowAll() => Search(new HomeSearch());

  /// <summary>"Processing" beside Your uploads: the Mine tab.</summary>
  [RelayCommand]
  private void ShowMyUploads() => ShowUploads(UploadListFilter.Mine);

  /// <summary>Opens a recently added document.</summary>
  [RelayCommand]
  private void OpenRecent(SearchResultItem? item)
  {
    if (item is not null)
    {
      DocumentRequested?.Invoke(this, item);
    }
  }

  /// <summary>An upload's row: a finished one opens its document, any other the Mine tab, which says more.</summary>
  [RelayCommand]
  private void OpenUpload(HomeUploadRow? row)
  {
    if (row is { IsReady: true, Entry.CanRead: true })
    {
      UploadedDocumentRequested?.Invoke(this, row.Entry);
    }
    else if (row is not null)
    {
      ShowMyUploads();
    }
  }

  private void OpenThisWeek()
  {
    DateOnly monday = WeeklyTypeChart.StartOfWeek(Today);
    Search(new HomeSearch(monday, monday.AddDays(6)));
  }

  private void Search(HomeSearch search) => SearchRequested?.Invoke(this, search);

  private void ShowUploads(UploadListFilter filter) => ProcessingRequested?.Invoke(this, filter);

  private DateOnly Today => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

  private void UpdateGreeting() => Greeting = HomeText.Greeting(_timeProvider.GetLocalNow().Hour, _callerName);

  private async Task LoadAsync()
  {
    if (!_authentication.IsSignedIn)
    {
      return;
    }

    CancelPolling();
    CancellationToken ct = ReplaceLoad();
    _loadedAt = _timeProvider.GetUtcNow();
    await Task.WhenAll(LoadRecentAsync(ct), LoadChartAsync(ct), LoadUploadsAsync(ct), LoadRoutedAsync(ct), LoadMineThisWeekAsync(ct));
    if (!ct.IsCancellationRequested)
    {
      PollUploads();
    }
  }

  private CancellationToken ReplaceLoad()
  {
    _load.Cancel();
    _load.Dispose();
    _load = new CancellationTokenSource();
    return _load.Token;
  }

  private async Task LoadRecentAsync(CancellationToken ct)
  {
    (bool failed, SearchPage? page) = await AskAsync(t => _apiClient.SearchAsync(string.Empty, SearchFilters.None, SearchSort.UploadedNewest, 0, RecentCount, t), ct);
    if (ct.IsCancellationRequested)
    {
      return;
    }

    Finish(RecentPart, failed);
    Visible.HasFailed = failed;
    if (page is not null)
    {
      Visible.Value = page.Total;
      Thumbnails.Reset();
      Recent.Clear();
      foreach (SearchHit hit in page.Hits)
      {
        SearchResultItem item = SearchResultItem.From(hit, _timeProvider.LocalTimeZone, showMatchingPages: false, _lists.AccessTip);
        Recent.Add(item);
        Thumbnails.Show(item);
      }
    }

    NotifyParts();
  }

  private async Task LoadMineThisWeekAsync(CancellationToken ct)
  {
    if (_callerId is not Guid caller)
    {
      return;
    }

    DateOnly monday = WeeklyTypeChart.StartOfWeek(Today);
    SearchFilters mine = new() { UploadedFrom = monday, UploadedTo = monday.AddDays(6), UploadedBy = [caller.ToString()] };
    (_, SearchPage? page) = await AskAsync(t => _apiClient.SearchAsync(string.Empty, mine, SearchSort.UploadedNewest, 0, 1, t), ct);
    if (!ct.IsCancellationRequested)
    {
      // Only a detail: without an answer the line stays empty.
      AddedThisWeek.Note = page is null ? string.Empty : FacetCountText.Of(page.Total) + " by you";
    }
  }

  private async Task LoadRoutedAsync(CancellationToken ct)
  {
    RoutedToMe.IsVisible = _lists.HasRoutedTags;
    if (!RoutedToMe.IsVisible)
    {
      return;
    }

    SearchFilters routed = new() { RoutedToMe = true };
    (bool failed, SearchPage? page) = await AskAsync(t => _apiClient.SearchAsync(string.Empty, routed, SearchSort.UploadedNewest, 0, 1, t), ct);
    if (!ct.IsCancellationRequested)
    {
      RoutedToMe.HasFailed = failed;
      RoutedToMe.Value = page?.Total ?? RoutedToMe.Value;
    }
  }

  private async Task LoadChartAsync(CancellationToken ct)
  {
    DateOnly today = Today;
    SearchFilters weeks = new() { UploadedFrom = WeeklyTypeChart.FirstWeek(today) };
    (bool failed, SearchFacets? totals) = await AskFacetsAsync(weeks, ct);
    if (ct.IsCancellationRequested)
    {
      return;
    }

    AddedThisWeek.HasFailed = failed;
    if (totals is null)
    {
      Finish(ChartPart, failed);
      NotifyParts();
      return;
    }

    AddedThisWeek.Value = WeeklyTypeChart.ThisWeek(totals.Uploaded, today);
    if (WeeklyTypeChart.HasLittleHistory(totals.Uploaded, today))
    {
      (failed, SearchFacets? days) = await AskFacetsAsync(new SearchFilters { UploadedFrom = WeeklyTypeChart.FirstDay(today) }, ct);
      if (!ct.IsCancellationRequested)
      {
        ShowChart(days is null ? null : WeeklyTypeChart.Daily(today, days.Uploaded), null, failed);
      }

      return;
    }

    IReadOnlyList<Guid> top = WeeklyTypeChart.TopTypes(totals.DocumentTypes, NameOf);
    (bool Failed, SearchFacets? Answer)[] answers = await Task.WhenAll(top.Select(id => AskFacetsAsync(weeks with { DocumentTypeIds = [id] }, ct)));
    if (ct.IsCancellationRequested)
    {
      return;
    }

    List<(Guid, FacetHistogram)> types = top.Zip(answers).Where(t => t.Second.Answer is not null).Select(t => (t.First, t.Second.Answer!.Uploaded)).ToList();
    if (types.Count < top.Count)
    {
      ShowChart(null, null, failed: true);
      return;
    }

    ShowChart(null, (today, totals.Uploaded, types), failed: false);
  }

  private void ShowChart(WeeklyTypeChart? daily, (DateOnly, FacetHistogram, IReadOnlyList<(Guid, FacetHistogram)>)? weekly, bool failed)
  {
    Finish(ChartPart, failed);
    if (!failed)
    {
      _weekly = weekly;
      Chart = daily ?? WeeklyChart();
    }

    NotifyParts();
  }

  private WeeklyTypeChart? WeeklyChart()
  {
    if (_weekly is not { } weekly)
    {
      return null;
    }

    IReadOnlyList<int> colors = _colors.Assign(weekly.Types.Select(t => t.TypeId).ToList());
    return WeeklyTypeChart.Weekly(weekly.Today, weekly.Totals, weekly.Types.Select((t, i) => new TypeCounts(t.TypeId, NameOf(t.TypeId), colors[i], t.Uploaded)).ToList());
  }

  private string NameOf(Guid typeId) => _lists.FindDocumentType(typeId)?.Name ?? "Unknown type";

  private async Task LoadUploadsAsync(CancellationToken ct)
  {
    _hasNewUpload = false;
    (bool failed, UploadList? list) = await AskAsync(t => _apiClient.ListUploadsAsync(UploadListFilter.Mine, null, UploadCount, t), ct);
    if (ct.IsCancellationRequested)
    {
      return;
    }

    Finish(UploadsPart, failed);
    ProcessingNow.HasFailed = failed;
    FailedUploads.HasFailed = failed;
    if (list is not null)
    {
      ProcessingNow.Value = list.Counts.InProgress;
      FailedUploads.Value = list.Counts.Failed;
      FailedUploads.Note = list.Counts.Failed > 0 ? FailedNote : NoFailedNote;
      ShowUploadRows(list.Items);
    }

    NotifyParts();
  }

  private void ShowUploadRows(IReadOnlyList<UploadEntry> entries)
  {
    if (!entries.Select(e => e.JobId).SequenceEqual(Uploads.Select(u => u.Entry.JobId)))
    {
      Uploads = entries.Select(e => new HomeUploadRow(e)).ToList();
      return;
    }

    foreach ((HomeUploadRow row, UploadEntry entry) in Uploads.Zip(entries))
    {
      row.Entry = entry;
    }
  }

  private async Task RetryUploadsAsync()
  {
    CancelPolling();
    CancellationToken ct = _load.Token;
    await LoadUploadsAsync(ct);
    if (!ct.IsCancellationRequested)
    {
      PollUploads();
    }
  }

  // An upload still on its way: being processed, or done but not in the index yet.
  private static bool IsOnItsWay(HomeUploadRow row) => row.IsProcessing || row is { IsReady: true, Entry.Indexed: false };

  private void PollUploads()
  {
    CancelPolling();
    if (IsShown && Uploads.Any(IsOnItsWay))
    {
      _polling = CancellationTokenSource.CreateLinkedTokenSource(_load.Token);

      // Not awaited: it runs until hidden or until everything is done. Never faults.
      _ = PollUploadsAsync(_polling.Token);
    }
  }

  private async Task PollUploadsAsync(CancellationToken ct)
  {
    try
    {
      while (Uploads.Any(IsOnItsWay))
      {
        HashSet<Guid> waiting = Uploads.Where(IsOnItsWay).Select(u => u.Entry.JobId).ToHashSet();
        await Task.Delay(ProcessingViewModel.ActiveRefreshInterval, _timeProvider, ct);
        await LoadUploadsAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (Uploads.Any(u => waiting.Contains(u.Entry.JobId) && u.IsReady && !IsOnItsWay(u)))
        {
          // Searchable now: the figures, the chart and the newest documents follow. This load starts its own polling.
          Pending = LoadAsync();
          return;
        }
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Hidden, loaded again or signed out.
    }
  }

  private void CancelPolling()
  {
    CancellationTokenSource? polling = _polling;
    _polling = null;
    polling?.Cancel();
    polling?.Dispose();
  }

  private void OnListsChanged(object? sender, EventArgs e)
  {
    if (_loadedAt is null || !_authentication.IsSignedIn)
    {
      return;
    }

    if (_weekly is not null)
    {
      Chart = WeeklyChart();
    }

    if (_lists.HasRoutedTags != RoutedToMe.IsVisible)
    {
      Pending = LoadRoutedAsync(_load.Token);
    }
  }

  private Task<(bool Failed, SearchFacets? Answer)> AskFacetsAsync(SearchFilters filters, CancellationToken ct) =>
    AskAsync(t => _apiClient.GetSearchFacetsAsync(string.Empty, filters, new FacetLimits(FacetOptions.ShortCount, FacetOptions.ShortCount, 1), t), ct);

  // One request, at most Concurrency at a time. No answer without Failed means it was cancelled.
  private async Task<(bool Failed, T? Answer)> AskAsync<T>(Func<CancellationToken, Task<T>> ask, CancellationToken ct)
    where T : class
  {
    try
    {
      await _requests.WaitAsync(ct);
      try
      {
        return (false, await ask(ct));
      }
      finally
      {
        _requests.Release();
      }
    }
    catch (ScriniumApiException)
    {
      return (true, null);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      return (false, null);
    }
  }

  private static void Finish(HomePart part, bool failed)
  {
    part.HasFailed = failed;
    part.IsLoaded |= !failed;
  }

  private void NotifyParts()
  {
    OnPropertyChanged(nameof(IsRecentEmpty));
    OnPropertyChanged(nameof(IsUploadsEmpty));
    OnPropertyChanged(nameof(HasChart));
    OnPropertyChanged(nameof(IsChartEmpty));
    OnPropertyChanged(nameof(ChartEmptyText));
    OnPropertyChanged(nameof(IsUploadOffered));
  }
}