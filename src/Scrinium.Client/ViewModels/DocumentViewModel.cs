using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Preferences;
using Scrinium.Client.Viewing;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One open document (DOCK-1): flips through one bundle's sheets in order, showing each sheet's page
/// PDF. The next pages and the previous one are fetched in the background and kept in the document's
/// own small cache, so every open document keeps its own page, cache and thumbnails. Its view (UI-18)
/// is kept per tab too: the page box, zoom, rotation, find in the document with its marks in the page
/// strip, its panels (UI-38) and Show OCR text (VIEW-2). The strip's thumbnails load only while on
/// screen. Closing the document (<see cref="Dispose"/>) cancels everything it still loads.
/// </summary>
public sealed partial class DocumentViewModel : ObservableObject, IDisposable
{
  /// <summary>How many pages after the current one are fetched ahead.</summary>
  public const int PrefetchAhead = 3;

  /// <summary>How many pages before the current one are fetched ahead.</summary>
  public const int PrefetchBehind = 1;

  /// <summary>How many pages the cache keeps.</summary>
  public const int CacheCapacity = 10;

  /// <summary>How many thumbnails are fetched at the same time.</summary>
  public const int ThumbnailConcurrency = 4;

  /// <summary>The sentence shown for a bundle without sheets.</summary>
  public const string NoPagesMessage = "This bundle has no sheets.";

  /// <summary>The title shown until the bundle's sheet list arrives.</summary>
  public const string PendingTitle = "Document";

  /// <summary>Find's status when no page matches.</summary>
  public const string NoMatchesText = "No matches";

  /// <summary>Find's note on a matching page that has no text layer to mark words on.</summary>
  public const string NoTextLayerNote = "match on this sheet, no text layer to mark";

  private readonly IScriniumApiClient _apiClient;
  private readonly PageCache _cache = new(CacheCapacity);
  private readonly ResultThumbnailLoader _thumbnailLoader;
  private readonly Dictionary<Guid, int> _sheetIndexes = new();

  // Fetches on their way, shared by showing and prefetching so a page is never fetched twice at once.
  private readonly Dictionary<Guid, Task<byte[]>> _inFlight = new();

  // Pages whose prefetch failed: prefetching skips them; showing one fetches it again.
  private readonly HashSet<Guid> _failed = new();

  // Bumped by Dispose; an answer for an older generation is dropped.
  private int _generation;

  // Bumped by every page change; a prefetch run for an older position stops.
  private int _position;

  private readonly CancellationTokenSource _bundleCancellation = new();
  private IReadOnlyList<BundleSheet> _sheets = [];
  private int _index;
  private ThumbnailItem? _currentThumbnail;

  // The sheet list's fetch while it runs (or after it failed); null before the first OpenAsync.
  private Task? _loading;

  // The sheet to show when the sheet list arrives: the last one OpenAsync asked for.
  private Guid _requestedSheet;
  private bool _disposed;
  private long? _documentNumber;

  // Find: bumped by every find and by a change of the query, so a stale answer is dropped.
  private int _findGeneration;

  // The query whose matching pages are shown (null for none), and those pages' 0-based positions.
  private string? _answeredFind;
  private List<int> _matches = [];
  private string? _findError;

  // A find asked for before the sheet list arrived; it runs when the list is shown.
  private string? _pendingFind;

  // What the viewer reported for the shown page; null until it has drawn it.
  private PageInfo? _pageInfo;

  /// <param name="apiClient">The API client.</param>
  /// <param name="bundleId">The bundle this document shows.</param>
  /// <param name="zoom">The zoom it starts at (the person's default, PREF-1); <c>null</c> for Fit width.</param>
  /// <exception cref="ArgumentNullException"><paramref name="apiClient"/> is null.</exception>
  public DocumentViewModel(IScriniumApiClient apiClient, Guid bundleId, ZoomOption? zoom = null)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    _apiClient = apiClient;
    BundleId = bundleId;
    _thumbnailLoader = new ResultThumbnailLoader(apiClient);
    Zoom = zoom ?? ZoomOption.FitWidth;
    Inspector = new InspectorViewModel(apiClient, bundleId);
    Inspector.PropertyChanged += OnInspectorPropertyChanged;
    PagesPanel.PropertyChanged += OnPagesPanelChanged;
    DetailsPanel.PropertyChanged += OnDetailsPanelChanged;
    PagesPanel.Restore(LocalPreferences.Default.PageStripPinned);
    DetailsPanel.Restore(LocalPreferences.Default.InspectorPinned);
  }

  /// <summary>The document's inspector (UI-14): facts, file metadata, the page's text and an access summary.</summary>
  public InspectorViewModel Inspector { get; }

  /// <summary>
  /// The Details panel (the inspector; the toolbar's details toggle). Open or closed is this document's own; the
  /// workspace keeps its pin the same in every open document (UI-38).
  /// </summary>
  public SidePanelState DetailsPanel { get; } = new();

  /// <summary>The Pages panel (the page strip and its toggle), shared as <see cref="DetailsPanel"/> is.</summary>
  public SidePanelState PagesPanel { get; } = new();

  /// <summary>The full title for the tab's tooltip: the display title once the facts arrive, else <see cref="Title"/>.</summary>
  [ObservableProperty]
  public partial string FullTitle { get; private set; } = PendingTitle;

  /// <summary>The bundle this document shows.</summary>
  public Guid BundleId { get; }

  /// <summary>
  /// The tab's title: "Document 10423" when the sheet list arrives, then "10423 · Lease agreement" once the
  /// inspector's facts arrive (see <see cref="DocumentTitle.ForTab"/>); <see cref="PendingTitle"/> before.
  /// </summary>
  [ObservableProperty]
  public partial string Title { get; private set; } = PendingTitle;

  /// <summary>"Sheet 2 of 5", or empty while no sheet list is loaded.</summary>
  [ObservableProperty]
  public partial string PageLabel { get; private set; } = string.Empty;

  /// <summary>The current page's PDF; <c>null</c> while it loads or when it failed.</summary>
  [ObservableProperty]
  public partial byte[]? CurrentPdf { get; private set; }

  /// <summary><c>true</c> while the sheet list or the current page is loading.</summary>
  [ObservableProperty]
  public partial bool IsLoading { get; private set; }

  /// <summary>Why the current page or the sheet list could not be loaded, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasPageError))]
  public partial string? PageError { get; private set; }

  /// <summary><c>true</c> when <see cref="PageError"/> is set.</summary>
  public bool HasPageError => PageError is not null;

  /// <summary>One entry per sheet of the open bundle, in bundle order; empty while none is open.</summary>
  public ObservableCollection<ThumbnailItem> Thumbnails { get; } = new();

  /// <summary><c>true</c> when a page before the current one exists.</summary>
  public bool CanGoPrevious => _sheets.Count > 0 && _index > 0;

  /// <summary><c>true</c> when a page after the current one exists.</summary>
  public bool CanGoNext => _index < _sheets.Count - 1;

  /// <summary>The 0-based position of the current page.</summary>
  public int CurrentIndex => _index;

  /// <summary>How many pages the open bundle has.</summary>
  public int PageCount => _sheets.Count;

  /// <summary>Fetches the strip's thumbnails while they are on screen (tests wait on it).</summary>
  public ResultThumbnailLoader ThumbnailLoader => _thumbnailLoader;

  /// <summary>The page box: the current page's number, or what the user is typing (see <see cref="GoToPageBoxAsync"/>).</summary>
  [ObservableProperty]
  public partial string PageBoxText { get; set; } = string.Empty;

  /// <summary>"/ 12" after the page box; empty while no sheet list is loaded.</summary>
  [ObservableProperty]
  public partial string PageCountText { get; private set; } = string.Empty;

  /// <summary>The zoom box's choice; Fit width at first.</summary>
  [ObservableProperty]
  public partial ZoomOption Zoom { get; set; }

  /// <summary>The page's extra turn clockwise: 0, 90, 180 or 270 degrees. Only the view turns.</summary>
  [ObservableProperty]
  public partial int Rotation { get; private set; }

  /// <summary>Whether recognized words are tinted on OCR pages (VIEW-2; kept per tab).</summary>
  [ObservableProperty]
  public partial bool ShowOcrText { get; set; }

  /// <summary><c>true</c> when the shown page's text comes from OCR (the viewer reported it; enables Show OCR text).</summary>
  [ObservableProperty]
  public partial bool IsOcrPage { get; private set; }

  /// <summary>How the viewer shows the page; changes with zoom, rotation, find and Show OCR text.</summary>
  [ObservableProperty]
  public partial PageViewState View { get; private set; } = PageViewState.Default;

  /// <summary>The zoom level the page has now, also under a fit option (as the viewer reported it; 100 before).</summary>
  public int ShownPercent => Zoom.Fit == ZoomFit.None ? Zoom.Percent : _pageInfo?.Percent ?? 100;

  /// <summary><c>true</c> when a larger zoom level exists.</summary>
  public bool CanZoomIn => ZoomOption.Larger(ShownPercent) is not null;

  /// <summary><c>true</c> when a smaller zoom level exists.</summary>
  public bool CanZoomOut => ZoomOption.Smaller(ShownPercent) is not null;

  /// <summary>The find box's text. Changing it drops the matching pages of the previous query.</summary>
  [ObservableProperty]
  public partial string FindText { get; set; } = string.Empty;

  /// <summary>"2 of 6", "– of 6" (the shown page doesn't match), <see cref="NoMatchesText"/>, or empty before a find.</summary>
  [ObservableProperty]
  public partial string FindStatus { get; private set; } = string.Empty;

  /// <summary>Why find failed, or <see cref="NoTextLayerNote"/>; <c>null</c> for nothing to say.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasFindNote))]
  public partial string? FindNote { get; private set; }

  /// <summary><c>true</c> when <see cref="FindNote"/> is set.</summary>
  public bool HasFindNote => FindNote is not null;

  /// <summary><c>true</c> while find waits for the server.</summary>
  [ObservableProperty]
  public partial bool IsFinding { get; private set; }

  /// <summary>The 0-based positions of find's matching pages, in page order; empty before a find.</summary>
  public IReadOnlyList<int> MatchingPageIndexes => _matches;

  /// <summary><c>true</c> when find has matching pages to move between.</summary>
  public bool HasMatches => _matches.Count > 0;

  /// <summary>
  /// <c>true</c> while the document is the selected tab of a pane, in the main window or a floating
  /// one (UI-19). Set by the desktop app's dock; linked paging only moves shown documents.
  /// </summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; }

  /// <summary><c>true</c> while two or more documents are shown, so the Link pages toggle is offered (UI-19).</summary>
  [ObservableProperty]
  public partial bool CanLinkPages { get; set; }

  /// <summary>The Link pages toggle (UI-19): off by default, kept while the document is open.</summary>
  [ObservableProperty]
  public partial bool IsPageLinked { get; set; }

  /// <summary>
  /// Raised when the user moves to another page (keys, buttons, the page box, the strip, find), with
  /// the number of pages moved. Not raised for <see cref="OpenAsync"/> or <see cref="MoveToAsync"/>,
  /// so linked paging (UI-19) never passes a move on twice.
  /// </summary>
  public event EventHandler<PageFlippedEventArgs>? PageFlipped;

  /// <summary>Returns find's status: "2 of 6", "– of 6" when the shown page isn't one of them, or <see cref="NoMatchesText"/>.</summary>
  /// <param name="position">The shown page's 0-based place among the matching pages, or -1.</param>
  /// <param name="count">How many pages match.</param>
  public static string DescribeFindPosition(int position, int count) =>
    count == 0 ? NoMatchesText
      : position < 0 ? string.Format(CultureInfo.InvariantCulture, "– of {0}", count)
      : string.Format(CultureInfo.InvariantCulture, "{0} of {1}", position + 1, count);

  /// <summary>Returns "Sheet {n} of {count}".</summary>
  /// <param name="index">The 0-based position.</param>
  /// <param name="count">How many pages the bundle has.</param>
  public static string DescribePage(int index, int count) =>
    string.Format(CultureInfo.InvariantCulture, "Sheet {0} of {1}", index + 1, count);

  /// <summary>
  /// Shows one of the bundle's sheets. The first call fetches the sheet list (and again after that
  /// fetch failed); a call while it is on its way changes which sheet is shown when it arrives; a
  /// later call goes to the sheet. A sheet that is not in the bundle opens the first page, or stays
  /// on the current one once the bundle is shown.
  /// </summary>
  /// <param name="sheetId">The sheet to show.</param>
  /// <param name="findQuery">
  /// The search the document is opened from (UI-18): fills the find box and finds its matching pages
  /// without leaving <paramref name="sheetId"/>. <c>null</c> or blank keeps the find box as it is.
  /// </param>
  /// <returns>A task that completes when the page is shown, the prefetch has finished and find has answered.</returns>
  public async Task OpenAsync(Guid sheetId, string? findQuery = null)
  {
    if (_disposed)
    {
      return;
    }

    string? query = string.IsNullOrWhiteSpace(findQuery) ? null : findQuery.Trim();
    if (query is not null && query != _answeredFind)
    {
      FindText = query;
      _pendingFind = query;
    }

    if (_sheets.Count > 0)
    {
      int index = FindIndex(_sheets, sheetId);
      Task show = index >= 0 && index != _index ? ShowAsync(index, passOn: false) : Task.CompletedTask;
      await Task.WhenAll(show, RunPendingFindAsync());
      return;
    }

    _requestedSheet = sheetId;
    if (_loading is { IsCompleted: false } running)
    {
      await running;
      return;
    }

    _loading = LoadAsync();
    await _loading;
  }

  private async Task LoadAsync()
  {
    int generation = _generation;
    CancellationToken ct = _bundleCancellation.Token;
    PageError = null;
    IsLoading = true;

    BundleSheets bundle;
    try
    {
      bundle = await _apiClient.GetBundleSheetsAsync(BundleId, ct);
    }
    catch (ScriniumApiException ex) when (generation == _generation)
    {
      PageError = ex.Message;
      IsLoading = false;
      return;
    }
    catch (ScriniumApiException)
    {
      // Closed; its error doesn't matter.
      return;
    }
    catch (OperationCanceledException) when (generation != _generation)
    {
      // Closed.
      return;
    }

    if (generation != _generation)
    {
      return;
    }

    if (Inspector.Details is null)
    {
      Title = DocumentTitle.For(bundle.DocumentNumber);
      FullTitle = Title;
    }

    _documentNumber = bundle.DocumentNumber;
    _sheets = bundle.Sheets;
    for (int i = 0; i < _sheets.Count; i++)
    {
      _sheetIndexes.TryAdd(_sheets[i].SheetId, i);
    }

    if (_sheets.Count == 0)
    {
      PageError = NoPagesMessage;
      IsLoading = false;
      RaiseNavigationChanged();
      return;
    }

    for (int i = 0; i < _sheets.Count; i++)
    {
      Thumbnails.Add(new ThumbnailItem(_sheets[i].SheetId, i));
    }

    PageCountText = string.Format(CultureInfo.InvariantCulture, "/ {0}", _sheets.Count);
    int start = FindIndex(_sheets, _requestedSheet);
    // The current page's fetch starts first; find and the inspector's facts (for the tab title) follow.
    Task show = ShowAsync(start < 0 ? 0 : start, passOn: false);
    await Task.WhenAll(show, RunPendingFindAsync(), Inspector.LoadAsync());
  }

  /// <summary>A strip entry came on screen: fetches its thumbnail (see <see cref="ResultThumbnailLoader.Show"/>).</summary>
  public void ShowThumbnail(ThumbnailItem item)
  {
    if (!_disposed)
    {
      _thumbnailLoader.Show(item);
    }
  }

  /// <summary>A strip entry left the screen: lets go of its thumbnail (see <see cref="ResultThumbnailLoader.Hide"/>).</summary>
  public void HideThumbnail(ThumbnailItem item)
  {
    if (!_disposed)
    {
      _thumbnailLoader.Hide(item);
    }
  }

  /// <summary>
  /// Goes to the page typed in the page box (Enter). Returns <c>false</c>, and puts the current page's
  /// number back, when it isn't a page of the document (the view shakes the box).
  /// </summary>
  public async Task<bool> GoToPageBoxAsync()
  {
    if (_sheets.Count > 0
      && int.TryParse(PageBoxText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
      && number >= 1
      && number <= _sheets.Count)
    {
      if (number - 1 != _index)
      {
        await ShowAsync(number - 1);
      }

      ResetPageBox();
      return true;
    }

    ResetPageBox();
    return false;
  }

  /// <summary>
  /// Goes to a page for linked paging (UI-19): the page box, strip and find follow as for any page
  /// change, but <see cref="PageFlipped"/> isn't raised, so the move isn't passed on again. Nothing
  /// happens before the sheet list arrives or after the document is closed.
  /// </summary>
  /// <param name="index">The 0-based page; it must be a page of the document.</param>
  /// <returns>A task that completes when the page is shown.</returns>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> isn't a page of a loaded document.</exception>
  public Task MoveToAsync(int index)
  {
    if (_disposed || _sheets.Count == 0)
    {
      return Task.CompletedTask;
    }

    ArgumentOutOfRangeException.ThrowIfNegative(index);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _sheets.Count);
    return index == _index ? Task.CompletedTask : ShowAsync(index, passOn: false);
  }

  /// <summary>Puts the current page's number back in the page box (it lost the focus).</summary>
  public void ResetPageBox()
  {
    PageBoxText = _sheets.Count == 0 ? string.Empty : (_index + 1).ToString(CultureInfo.InvariantCulture);
  }

  /// <summary>The viewer drew the shown page: keeps its zoom level, whether it is an OCR page and whether it has a text layer.</summary>
  /// <param name="info">What the viewer reported.</param>
  /// <exception cref="ArgumentNullException"><paramref name="info"/> is null.</exception>
  public void ReportPage(PageInfo info)
  {
    ArgumentNullException.ThrowIfNull(info);
    _pageInfo = info;
    IsOcrPage = info.IsOcr;
    RaiseZoomChanged();
    RefreshFindStatus();
  }

  /// <summary>Closes the document: cancels everything still loading and drops late answers.</summary>
  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    _generation++;
    _position++;
    _findGeneration++;
    _thumbnailLoader.Dispose();
    Inspector.PropertyChanged -= OnInspectorPropertyChanged;
    Inspector.Dispose();
    _bundleCancellation.Cancel();
    _bundleCancellation.Dispose();
  }

  partial void OnZoomChanged(ZoomOption value)
  {
    RaiseZoomChanged();
    RefreshView();
  }

  partial void OnRotationChanged(int value) => RefreshView();

  partial void OnShowOcrTextChanged(bool value) => RefreshView();

  partial void OnFindTextChanged(string value)
  {
    string query = value?.Trim() ?? string.Empty;
    if (query != _answeredFind && query != _pendingFind)
    {
      ClearFind();
    }
  }

  [RelayCommand(CanExecute = nameof(CanZoomIn))]
  private void ZoomIn()
  {
    if (ZoomOption.Larger(ShownPercent) is { } larger)
    {
      Zoom = larger;
    }
  }

  [RelayCommand(CanExecute = nameof(CanZoomOut))]
  private void ZoomOut()
  {
    if (ZoomOption.Smaller(ShownPercent) is { } smaller)
    {
      Zoom = smaller;
    }
  }

  /// <summary>Back to Fit width (Ctrl+0).</summary>
  [RelayCommand]
  private void ResetZoom() => Zoom = ZoomOption.FitWidth;

  /// <summary>Turns the view a quarter turn clockwise.</summary>
  [RelayCommand]
  private void Rotate() => Rotation = (Rotation + 90) % 360;

  /// <summary>
  /// Enter in the find box: finds the query's matching pages and goes to the first one from the shown
  /// page on; the same query again goes to the next one. A blank box clears find.
  /// </summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task SubmitFindAsync()
  {
    string query = FindText?.Trim() ?? string.Empty;
    if (query.Length == 0)
    {
      ClearFind();
      return Task.CompletedTask;
    }

    if (query == _answeredFind)
    {
      return FindNextAsync();
    }

    return RunFindAsync(query, moveToMatch: true);
  }

  /// <summary>Goes to the next matching page, wrapping around to the first (Enter, Down, F3).</summary>
  [RelayCommand(CanExecute = nameof(HasMatches), AllowConcurrentExecutions = true)]
  private Task FindNextAsync()
  {
    if (_matches.Count == 0)
    {
      return Task.CompletedTask;
    }

    int target = _matches.FirstOrDefault(m => m > _index, _matches[0]);
    return target == _index ? Task.CompletedTask : ShowAsync(target);
  }

  /// <summary>Goes to the previous matching page, wrapping around to the last (Shift+Enter, Up, Shift+F3).</summary>
  [RelayCommand(CanExecute = nameof(HasMatches), AllowConcurrentExecutions = true)]
  private Task FindPreviousAsync()
  {
    if (_matches.Count == 0)
    {
      return Task.CompletedTask;
    }

    int target = _matches.LastOrDefault(m => m < _index, _matches[^1]);
    return target == _index ? Task.CompletedTask : ShowAsync(target);
  }

  private Task RunPendingFindAsync()
  {
    if (_pendingFind is not string query || _sheets.Count == 0)
    {
      return Task.CompletedTask;
    }

    _pendingFind = null;
    return RunFindAsync(query, moveToMatch: false);
  }

  private async Task RunFindAsync(string query, bool moveToMatch)
  {
    if (_disposed)
    {
      return;
    }

    if (_documentNumber is not long documentNumber)
    {
      // Runs when the sheet list arrives.
      _pendingFind = query;
      return;
    }

    int generation = ++_findGeneration;
    CancellationToken ct = _bundleCancellation.Token;
    _findError = null;
    IsFinding = true;
    try
    {
      SearchPage page = await _apiClient.FindInDocumentAsync(query, documentNumber, ct);
      if (generation != _findGeneration)
      {
        return;
      }

      SearchHit? hit = page.Hits.FirstOrDefault(h => h.BundleId == BundleId) ?? (page.Hits.Count > 0 ? page.Hits[0] : null);
      _matches = MatchIndexes(hit?.MatchingPages ?? []);
      _answeredFind = query;
      MarkMatchingThumbnails();
      RaiseFindChanged();
      if (moveToMatch && _matches.Count > 0)
      {
        int target = _matches.FirstOrDefault(m => m >= _index, _matches[0]);
        if (target != _index)
        {
          await ShowAsync(target);
        }
      }
    }
    catch (ScriniumApiException ex) when (generation == _findGeneration)
    {
      _findError = ex.Message;
      RefreshFindStatus();
    }
    catch (ScriniumApiException)
    {
      // The query changed or the document closed; the error doesn't matter.
    }
    catch (OperationCanceledException) when (_disposed)
    {
      // The document was closed.
    }
    finally
    {
      if (generation == _findGeneration)
      {
        IsFinding = false;
      }
    }
  }

  // The matching pages' positions in this bundle, in page order: by sheet, else by page number.
  private List<int> MatchIndexes(IReadOnlyList<MatchingPage> pages)
  {
    SortedSet<int> indexes = [];
    foreach (MatchingPage page in pages)
    {
      if (_sheetIndexes.TryGetValue(page.SheetId, out int index))
      {
        indexes.Add(index);
      }
      else if (page.PageNumber >= 1 && page.PageNumber <= _sheets.Count)
      {
        indexes.Add(page.PageNumber - 1);
      }
    }

    return [.. indexes];
  }

  private void ClearFind()
  {
    _findGeneration++;
    _answeredFind = null;
    _pendingFind = null;
    _findError = null;
    _matches = [];
    IsFinding = false;
    MarkMatchingThumbnails();
    RaiseFindChanged();
  }

  private void MarkMatchingThumbnails()
  {
    foreach (ThumbnailItem item in Thumbnails)
    {
      item.FindOrder = null;
    }

    for (int i = 0; i < _matches.Count; i++)
    {
      if (_matches[i] < Thumbnails.Count)
      {
        Thumbnails[_matches[i]].FindOrder = i + 1;
      }
    }
  }

  private void RaiseFindChanged()
  {
    OnPropertyChanged(nameof(MatchingPageIndexes));
    OnPropertyChanged(nameof(HasMatches));
    FindNextCommand.NotifyCanExecuteChanged();
    FindPreviousCommand.NotifyCanExecuteChanged();
    RefreshView();
    RefreshFindStatus();
  }

  private void RefreshFindStatus()
  {
    if (_answeredFind is null)
    {
      FindStatus = string.Empty;
      FindNote = _findError;
      return;
    }

    int position = Math.Max(_matches.BinarySearch(_index), -1);
    FindStatus = DescribeFindPosition(position, _matches.Count);
    FindNote = _findError ?? (position >= 0 && _pageInfo is { HasText: false } ? NoTextLayerNote : null);
  }

  private void RefreshView()
  {
    View = new PageViewState(
      Zoom.Fit,
      Zoom.Fit == ZoomFit.None ? Zoom.Percent : 100,
      Rotation,
      _answeredFind is null ? [] : FindTerms.Parse(_answeredFind),
      ShowOcrText);
  }

  private void RaiseZoomChanged()
  {
    OnPropertyChanged(nameof(ShownPercent));
    OnPropertyChanged(nameof(CanZoomIn));
    OnPropertyChanged(nameof(CanZoomOut));
    ZoomInCommand.NotifyCanExecuteChanged();
    ZoomOutCommand.NotifyCanExecuteChanged();
  }

  [RelayCommand(CanExecute = nameof(CanGoPrevious), AllowConcurrentExecutions = true)]
  private Task PreviousAsync() => CanGoPrevious ? ShowAsync(_index - 1) : Task.CompletedTask;

  [RelayCommand(CanExecute = nameof(CanGoNext), AllowConcurrentExecutions = true)]
  private Task NextAsync() => CanGoNext ? ShowAsync(_index + 1) : Task.CompletedTask;

  [RelayCommand(CanExecute = nameof(CanGoPrevious), AllowConcurrentExecutions = true)]
  private Task FirstAsync() => CanGoPrevious ? ShowAsync(0) : Task.CompletedTask;

  [RelayCommand(CanExecute = nameof(CanGoNext), AllowConcurrentExecutions = true)]
  private Task LastAsync() => CanGoNext ? ShowAsync(_sheets.Count - 1) : Task.CompletedTask;

  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task GoToPageAsync(ThumbnailItem? item)
  {
    if (item is null || item.Index >= Thumbnails.Count || !ReferenceEquals(Thumbnails[item.Index], item) || item.Index == _index)
    {
      return Task.CompletedTask;
    }

    return ShowAsync(item.Index);
  }

  private static int FindIndex(IReadOnlyList<BundleSheet> sheets, Guid sheetId)
  {
    for (int i = 0; i < sheets.Count; i++)
    {
      if (sheets[i].SheetId == sheetId)
      {
        return i;
      }
    }

    return -1;
  }

  /// <summary>
  /// A click elsewhere (UI-38): closes this document's flyout. Details stays open while an edit in it isn't finished
  /// (<see cref="DocumentPropertiesViewModel.HasUnfinishedEdit"/>).
  /// </summary>
  public void DismissFlyouts()
  {
    PagesPanel.Dismiss();
    if (!Inspector.Properties.HasUnfinishedEdit)
    {
      DetailsPanel.Dismiss();
    }
  }

  /// <summary>Closes this document's flyout whatever happens in it: Escape, or the document is no longer shown.</summary>
  /// <returns><c>true</c> when a flyout was closed.</returns>
  public bool CloseFlyouts() => PagesPanel.Dismiss() | DetailsPanel.Dismiss();

  // At most one flyout is open per document.
  private void OnPagesPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SidePanelState.IsFlyout) && PagesPanel.IsFlyout)
    {
      DetailsPanel.Dismiss();
    }
  }

  private void OnDetailsPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SidePanelState.IsFlyout) && DetailsPanel.IsFlyout)
    {
      PagesPanel.Dismiss();
    }
    else if (e.PropertyName == nameof(SidePanelState.IsOpen))
    {
      Inspector.IsActive = DetailsPanel.IsOpen;
      if (!DetailsPanel.IsOpen && Inspector.Properties.Notice.IsOpen)
      {
        // The notice's question can't be answered in a closed panel: nothing changes.
        Inspector.Properties.Notice.CancelCommand.Execute(null);
      }
    }
  }

  private void OnInspectorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(InspectorViewModel.Details) && Inspector.Details is BundleDetails details)
    {
      Title = DocumentTitle.ForTab(details.DocumentNumber, details.Title, details.FileTitle, details.Files.Count > 0 ? details.Files[0].FileName : null);
      FullTitle = details.DisplayTitle;
    }
  }

  // passOn: false for moves the user didn't make here (opening, linked paging), which don't raise PageFlipped.
  private async Task ShowAsync(int index, bool passOn = true)
  {
    if (_disposed)
    {
      return;
    }

    int generation = _generation;
    int position = ++_position;
    CancellationToken ct = _bundleCancellation.Token;
    int from = _index;
    _index = index;
    MarkCurrentThumbnail(index);
    PageLabel = DescribePage(index, _sheets.Count);
    ResetPageBox();
    PageError = null;
    _pageInfo = _pageInfo is null ? null : _pageInfo with { HasText = true, IsOcr = false, Marks = 0 };
    IsOcrPage = false;
    RaiseNavigationChanged();
    RefreshFindStatus();
    if (passOn && index != from)
    {
      PageFlipped?.Invoke(this, new PageFlippedEventArgs(index - from));
    }

    Guid sheetId = _sheets[index].SheetId;
    _ = Inspector.ShowPageAsync(sheetId);
    if (_cache.TryGet(sheetId, out byte[] cached))
    {
      CurrentPdf = cached;
      IsLoading = false;
    }
    else
    {
      CurrentPdf = null;
      IsLoading = true;
      _failed.Remove(sheetId);
      try
      {
        byte[] pdf = await FetchAsync(sheetId, ct);
        if (position != _position)
        {
          return;
        }

        CurrentPdf = pdf;
      }
      catch (ScriniumApiException ex) when (position == _position)
      {
        PageError = ex.Message;
      }
      catch (ScriniumApiException)
      {
        // The user flipped on or closed the document; the error doesn't matter.
        return;
      }
      catch (OperationCanceledException) when (position != _position)
      {
        // The document was closed.
        return;
      }
      finally
      {
        if (position == _position)
        {
          IsLoading = false;
        }
      }
    }

    if (generation == _generation)
    {
      await PrefetchAsync(position, ct);
    }
  }

  // Fetches the next pages, then the previous one, one at a time; stops when the user flips on.
  private async Task PrefetchAsync(int position, CancellationToken ct)
  {
    foreach (int index in PrefetchOrder(_index, _sheets.Count))
    {
      if (position != _position)
      {
        return;
      }

      Guid sheetId = _sheets[index].SheetId;
      // A page already on its way is not waited for: the user may be waiting on the next prefetch.
      if (_cache.Contains(sheetId) || _failed.Contains(sheetId) || _inFlight.ContainsKey(sheetId))
      {
        continue;
      }

      try
      {
        await FetchAsync(sheetId, ct);
      }
      catch (ScriniumApiException) when (position == _position)
      {
        // Shown when the user reaches this page, which fetches it again.
        _failed.Add(sheetId);
      }
      catch (ScriniumApiException)
      {
        return;
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested)
      {
        return;
      }
    }
  }

  private static IEnumerable<int> PrefetchOrder(int index, int count)
  {
    for (int i = index + 1; i <= index + PrefetchAhead && i < count; i++)
    {
      yield return i;
    }

    for (int i = index - 1; i >= index - PrefetchBehind && i >= 0; i--)
    {
      yield return i;
    }
  }

  private Task<byte[]> FetchAsync(Guid sheetId, CancellationToken ct)
  {
    if (_inFlight.TryGetValue(sheetId, out Task<byte[]>? running))
    {
      return running;
    }

    Task<byte[]> fetch = FetchAndCacheAsync(sheetId, _generation, ct);
    if (!fetch.IsCompleted)
    {
      _inFlight[sheetId] = fetch;
    }

    return fetch;
  }

  private async Task<byte[]> FetchAndCacheAsync(Guid sheetId, int generation, CancellationToken ct)
  {
    try
    {
      byte[] pdf = await _apiClient.GetPagePdfAsync(sheetId, ct);
      if (generation == _generation)
      {
        _cache.Add(sheetId, pdf);
      }

      return pdf;
    }
    finally
    {
      if (generation == _generation)
      {
        _inFlight.Remove(sheetId);
      }
    }
  }

  private void MarkCurrentThumbnail(int index)
  {
    if (_currentThumbnail is not null)
    {
      _currentThumbnail.IsCurrent = false;
    }

    _currentThumbnail = index < Thumbnails.Count ? Thumbnails[index] : null;
    if (_currentThumbnail is not null)
    {
      _currentThumbnail.IsCurrent = true;
    }
  }

  private void RaiseNavigationChanged()
  {
    OnPropertyChanged(nameof(CanGoPrevious));
    OnPropertyChanged(nameof(CanGoNext));
    OnPropertyChanged(nameof(CurrentIndex));
    OnPropertyChanged(nameof(PageCount));
    PreviousCommand.NotifyCanExecuteChanged();
    NextCommand.NotifyCanExecuteChanged();
    FirstCommand.NotifyCanExecuteChanged();
    LastCommand.NotifyCanExecuteChanged();
  }
}