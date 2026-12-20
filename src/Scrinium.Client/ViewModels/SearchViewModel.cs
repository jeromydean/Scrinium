using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>The search box and the result list, which loads more pages as the user scrolls.</summary>
public sealed partial class SearchViewModel : ObservableObject
{
  /// <summary>How many results one page loads.</summary>
  public const int PageSize = 50;

  /// <summary>The largest <c>offset</c> the API accepts.</summary>
  public const int MaxOffset = 10_000;

  private readonly IScriniumApiClient _apiClient;

  // Bumped by every search and by Clear; an answer for an older generation is dropped.
  private int _generation;
  private string _currentQuery = string.Empty;
  private bool _hasResults;

  public SearchViewModel(IScriniumApiClient apiClient)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    _apiClient = apiClient;
    Results.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ResultSummary));
  }

  /// <summary>The search text.</summary>
  [ObservableProperty]
  public partial string Query { get; set; } = string.Empty;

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
    Results.Clear();
    _hasResults = false;
    Total = 0;
    SearchError = null;
    IsSearching = false;
    IsLoadingMore = false;
    OnPropertyChanged(nameof(ResultSummary));
  }

  // More pages exist, but the next offset is beyond what the API serves.
  private static bool IsAtOffsetLimit(int shown, long total) => shown < total && shown > MaxOffset;

  // Concurrent runs are allowed: a new search starts at once and the older one is dropped.
  [RelayCommand(AllowConcurrentExecutions = true)]
  private async Task SearchAsync(CancellationToken ct)
  {
    int generation = ++_generation;
    LoadMoreCommand.Cancel();
    _currentQuery = Query?.Trim() ?? string.Empty;
    Results.Clear();
    _hasResults = false;
    Total = 0;
    SearchError = null;
    IsLoadingMore = false;
    IsSearching = true;
    OnPropertyChanged(nameof(ResultSummary));
    try
    {
      SearchPage page = await _apiClient.SearchAsync(_currentQuery, SearchFilters.None, 0, PageSize, ct);
      if (generation != _generation)
      {
        return;
      }

      Append(page);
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
  }

  [RelayCommand]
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
    try
    {
      SearchPage page = await _apiClient.SearchAsync(_currentQuery, SearchFilters.None, offset, PageSize, ct);
      if (generation != _generation)
      {
        return;
      }

      Append(page);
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
  }

  private void Append(SearchPage page)
  {
    foreach (SearchHit hit in page.Hits)
    {
      Results.Add(SearchResultItem.From(hit));
    }

    // An empty page means fewer results exist than the total said (documents were removed): stop loading.
    Total = page.Hits.Count == 0 ? Results.Count : Math.Max(page.Total, Results.Count);
    _hasResults = true;
    OnPropertyChanged(nameof(ResultSummary));
  }
}