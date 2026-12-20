using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The search box, the filter panel and the result list, which loads more pages as the user scrolls.
/// Each loaded page's thumbnails are fetched after its rows are shown.
/// </summary>
public sealed partial class SearchViewModel : ObservableObject
{
  /// <summary>How many results one page loads.</summary>
  public const int PageSize = 50;

  /// <summary>How many thumbnails are fetched at the same time (the viewer's limit).</summary>
  public const int ThumbnailConcurrency = ViewerViewModel.ThumbnailConcurrency;

  /// <summary>The largest <c>offset</c> the API accepts.</summary>
  public const int MaxOffset = 10_000;

  private readonly IScriniumApiClient _apiClient;
  private readonly TimeProvider _timeProvider;

  // Bumped by every search and by Clear; an answer for an older generation is dropped.
  private int _generation;
  private string _currentQuery = string.Empty;
  private SearchFilters _currentFilters = SearchFilters.None;
  private bool _hasResults;

  public SearchViewModel(IScriniumApiClient apiClient, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _timeProvider = timeProvider;
    Results.CollectionChanged += (_, _) => NotifyResultState();
  }

  /// <summary>The search text.</summary>
  [ObservableProperty]
  public partial string Query { get; set; } = string.Empty;

  /// <summary>The filter panel. Its values apply when the search runs.</summary>
  public SearchFiltersViewModel Filters { get; } = new();

  /// <summary>The results loaded so far.</summary>
  public ObservableCollection<SearchResultItem> Results { get; } = [];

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
  /// "No documents found." or "{shown} of {total} shown"; <c>null</c> until a search has answered.
  /// </summary>
  public string? ResultSummary => _hasResults ? Summarize(Results.Count, Total) : null;

  /// <summary><c>true</c> once a search has answered and the list shows its results.</summary>
  public bool HasAnswered => _hasResults;

  /// <summary><c>true</c> when a search has answered with no results.</summary>
  public bool IsEmptyResult => _hasResults && Results.Count == 0;

  /// <summary>Returns the summary shown under the search box.</summary>
  /// <param name="shown">How many results are loaded.</param>
  /// <param name="total">How many match in all.</param>
  public static string Summarize(int shown, long total)
  {
    if (shown == 0 && total == 0)
    {
      return "No documents found.";
    }

    string summary = string.Format(CultureInfo.InvariantCulture, "{0} of {1} shown", shown, total);
    return IsAtOffsetLimit(shown, total) ? summary + " (showing the first 10,000)" : summary;
  }

  /// <summary>Empties the query, the results and any error, and drops answers still on their way.</summary>
  public void Clear()
  {
    _generation++;
    SearchCommand.Cancel();
    LoadMoreCommand.Cancel();
    Query = string.Empty;
    _currentQuery = string.Empty;
    _currentFilters = SearchFilters.None;
    Results.Clear();
    _hasResults = false;
    Total = 0;
    SearchError = null;
    IsSearching = false;
    IsLoadingMore = false;
    NotifyResultState();
  }

  private void NotifyResultState()
  {
    OnPropertyChanged(nameof(ResultSummary));
    OnPropertyChanged(nameof(HasAnswered));
    OnPropertyChanged(nameof(IsEmptyResult));
  }

  // More pages exist, but the next offset is beyond what the API serves.
  private static bool IsAtOffsetLimit(int shown, long total) => shown < total && shown > MaxOffset;

  // Concurrent runs are allowed: a new search starts at once and the older one is dropped.
  [RelayCommand(AllowConcurrentExecutions = true)]
  private async Task SearchAsync(CancellationToken ct)
  {
    if (!Filters.TryBuild(out SearchFilters filters, out string? filterError))
    {
      // Nothing is sent; the list stays as it was.
      SearchError = filterError;
      return;
    }

    int generation = ++_generation;
    LoadMoreCommand.Cancel();
    _currentQuery = Query?.Trim() ?? string.Empty;
    _currentFilters = filters;
    Results.Clear();
    _hasResults = false;
    Total = 0;
    SearchError = null;
    IsLoadingMore = false;
    IsSearching = true;
    NotifyResultState();
    IReadOnlyList<SearchResultItem> added = [];
    try
    {
      SearchPage page = await _apiClient.SearchAsync(_currentQuery, filters, 0, PageSize, ct);
      if (generation != _generation)
      {
        return;
      }

      added = Append(page);
      IsSearching = false;
    }
    catch (ScriniumApiException ex) when (generation == _generation)
    {
      SearchError = ex.Message;
    }
    catch (ScriniumApiException)
    {
      // A newer search or Clear has replaced this one; its error doesn't matter.
    }
    catch (OperationCanceledException) when (generation != _generation)
    {
      // Replaced by a newer search or by Clear.
    }
    finally
    {
      if (generation == _generation)
      {
        IsSearching = false;
      }
    }

    await LoadThumbnailsAsync(added, generation, ct);
  }

  /// <summary>Empties the filter panel, and searches again when a search has already answered.</summary>
  [RelayCommand]
  private async Task ClearFiltersAsync(CancellationToken ct)
  {
    Filters.Clear();
    if (_hasResults)
    {
      await SearchAsync(ct);
    }
  }

  // Concurrent runs are allowed so a run still fetching its thumbnails doesn't block the next page;
  // IsLoadingMore keeps two page loads from overlapping.
  [RelayCommand(AllowConcurrentExecutions = true)]
  private async Task LoadMoreAsync(CancellationToken ct)
  {
    int offset = Results.Count;
    if (!_hasResults || IsSearching || IsLoadingMore || offset >= Total || offset > MaxOffset)
    {
      return;
    }

    int generation = _generation;
    SearchError = null;
    IsLoadingMore = true;
    IReadOnlyList<SearchResultItem> added = [];
    try
    {
      SearchPage page = await _apiClient.SearchAsync(_currentQuery, _currentFilters, offset, PageSize, ct);
      if (generation != _generation)
      {
        return;
      }

      added = Append(page);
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
    }

    await LoadThumbnailsAsync(added, generation, ct);
  }

  private List<SearchResultItem> Append(SearchPage page)
  {
    TimeZoneInfo zone = _timeProvider.LocalTimeZone;
    List<SearchResultItem> added = new(page.Hits.Count);
    foreach (SearchHit hit in page.Hits)
    {
      SearchResultItem item = SearchResultItem.From(hit, zone);
      added.Add(item);
      Results.Add(item);
    }

    // An empty page means fewer results exist than the total said (documents were removed): stop loading.
    Total = page.Hits.Count == 0 ? Results.Count : Math.Max(page.Total, Results.Count);
    _hasResults = true;
    NotifyResultState();
    return added;
  }

  // Fetches the rows' thumbnails in row order, at most ThumbnailConcurrency at a time. A newer search
  // or Clear stops the workers after their current fetch and drops its answer.
  private async Task LoadThumbnailsAsync(IReadOnlyList<SearchResultItem> items, int generation, CancellationToken ct)
  {
    if (items.Count == 0)
    {
      return;
    }

    int next = -1;

    async Task WorkAsync()
    {
      while (generation == _generation)
      {
        int i = Interlocked.Increment(ref next);
        if (i >= items.Count)
        {
          return;
        }

        SearchResultItem item = items[i];
        try
        {
          byte[] image = await _apiClient.GetThumbnailAsync(item.SheetId, ct);
          if (generation == _generation)
          {
            item.Image = image;
          }
        }
        catch (ScriniumApiException)
        {
          // Not retried; the row keeps its placeholder, and the search itself didn't fail.
          if (generation == _generation)
          {
            item.HasFailed = true;
          }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
          // The search was cancelled (Clear).
          return;
        }
      }
    }

    Task[] workers = new Task[Math.Min(ThumbnailConcurrency, items.Count)];
    for (int w = 0; w < workers.Length; w++)
    {
      workers[w] = WorkAsync();
    }

    await Task.WhenAll(workers);
  }
}