using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Viewing;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The page viewer: flips through one bundle's sheets in order, showing each sheet's page PDF. The
/// next pages and the previous one are fetched in the background and kept in a small cache.
/// </summary>
public sealed partial class ViewerViewModel : ObservableObject, IDisposable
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
  public const string NoPagesMessage = "This bundle has no pages.";

  private readonly IScriniumApiClient _apiClient;
  private readonly PageCache _cache = new(CacheCapacity);

  // Fetches on their way, shared by showing and prefetching so a page is never fetched twice at once.
  private readonly Dictionary<Guid, Task<byte[]>> _inFlight = new();

  // Pages whose prefetch failed: prefetching skips them; showing one fetches it again.
  private readonly HashSet<Guid> _failed = new();

  // Bumped by every OpenAsync and Close; an answer for an older generation is dropped.
  private int _generation;

  // Bumped by every page change; a prefetch run for an older position stops.
  private int _position;

  private CancellationTokenSource _bundleCancellation = new();
  private IReadOnlyList<BundleSheet> _sheets = [];
  private int _index;
  private ThumbnailItem? _currentThumbnail;

  public ViewerViewModel(IScriniumApiClient apiClient)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    _apiClient = apiClient;
  }

  /// <summary><c>true</c> while a bundle is open in the viewer.</summary>
  [ObservableProperty]
  public partial bool IsOpen { get; private set; }

  /// <summary>The open bundle's name.</summary>
  [ObservableProperty]
  public partial string Title { get; private set; } = string.Empty;

  /// <summary>"Page 2 of 5", or empty while no sheet list is loaded.</summary>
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

  /// <summary>Returns "Page {n} of {count}".</summary>
  /// <param name="index">The 0-based position.</param>
  /// <param name="count">How many pages the bundle has.</param>
  public static string DescribePage(int index, int count) =>
    string.Format(CultureInfo.InvariantCulture, "Page {0} of {1}", index + 1, count);

  /// <summary>
  /// Opens a bundle at one of its sheets. A sheet that is no longer in the bundle opens the root.
  /// Anything still loading for the previous bundle is cancelled.
  /// </summary>
  /// <param name="bundleId">The bundle (its root sheet's id).</param>
  /// <param name="sheetId">The sheet to show first.</param>
  /// <returns>A task that completes when the page is shown and the prefetch and thumbnails have finished.</returns>
  public async Task OpenAsync(Guid bundleId, Guid sheetId)
  {
    CancellationToken ct = Reset(isOpen: true);
    int generation = _generation;
    IsLoading = true;

    BundleSheets bundle;
    try
    {
      bundle = await _apiClient.GetBundleSheetsAsync(bundleId, ct);
    }
    catch (ScriniumApiException ex) when (generation == _generation)
    {
      PageError = ex.Message;
      IsLoading = false;
      return;
    }
    catch (ScriniumApiException)
    {
      // Replaced by another bundle or closed; its error doesn't matter.
      return;
    }
    catch (OperationCanceledException) when (generation != _generation)
    {
      // Replaced by another bundle or closed.
      return;
    }

    if (generation != _generation)
    {
      return;
    }

    Title = DocumentTitle.For(bundle.DocumentNumber);
    _sheets = bundle.Sheets;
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

    int start = FindIndex(_sheets, sheetId);
    // The current page's fetch starts first; the thumbnails follow.
    Task show = ShowAsync(start < 0 ? 0 : start);
    Task thumbnails = LoadThumbnailsAsync(generation, ct);
    await Task.WhenAll(show, thumbnails);
  }

  /// <summary>Cancels everything still loading.</summary>
  public void Dispose()
  {
    _generation++;
    _position++;
    _bundleCancellation.Cancel();
    _bundleCancellation.Dispose();
  }

  /// <summary>Closes the viewer and cancels everything still loading.</summary>
  [RelayCommand]
  public void Close()
  {
    Reset(isOpen: false);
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

  // Cancels the open bundle's fetches and empties the viewer; returns the token for the next bundle.
  private CancellationToken Reset(bool isOpen)
  {
    _generation++;
    _position++;
    _bundleCancellation.Cancel();
    _bundleCancellation.Dispose();
    _bundleCancellation = new CancellationTokenSource();
    _cache.Clear();
    _inFlight.Clear();
    _failed.Clear();
    _sheets = [];
    _index = 0;
    _currentThumbnail = null;
    Thumbnails.Clear();
    IsOpen = isOpen;
    Title = string.Empty;
    PageLabel = string.Empty;
    CurrentPdf = null;
    PageError = null;
    IsLoading = false;
    RaiseNavigationChanged();
    return _bundleCancellation.Token;
  }

  private async Task ShowAsync(int index)
  {
    int generation = _generation;
    int position = ++_position;
    CancellationToken ct = _bundleCancellation.Token;
    _index = index;
    MarkCurrentThumbnail(index);
    PageLabel = DescribePage(index, _sheets.Count);
    PageError = null;
    RaiseNavigationChanged();

    Guid sheetId = _sheets[index].SheetId;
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
        // The user flipped on, opened another bundle or closed the viewer; the error doesn't matter.
        return;
      }
      catch (OperationCanceledException) when (position != _position)
      {
        // Another bundle was opened or the viewer was closed.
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

  // Fetches every thumbnail once, in bundle order, at most ThumbnailConcurrency at a time.
  private async Task LoadThumbnailsAsync(int generation, CancellationToken ct)
  {
    ThumbnailItem[] items = [.. Thumbnails];
    int next = -1;

    async Task WorkAsync()
    {
      while (generation == _generation)
      {
        int i = Interlocked.Increment(ref next);
        if (i >= items.Length)
        {
          return;
        }

        ThumbnailItem item = items[i];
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
          // Not retried while the bundle stays open; the strip shows a placeholder.
          if (generation == _generation)
          {
            item.HasFailed = true;
          }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
          // Another bundle was opened or the viewer was closed.
          return;
        }
      }
    }

    Task[] workers = new Task[Math.Min(ThumbnailConcurrency, items.Length)];
    for (int w = 0; w < workers.Length; w++)
    {
      workers[w] = WorkAsync();
    }

    await Task.WhenAll(workers);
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