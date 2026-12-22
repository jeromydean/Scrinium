using Scrinium.Client.Api;
using Scrinium.Client.Viewing;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Fetches thumbnails only for rows on screen (UI-10): the result rows, and the page strip of an
/// open document (UI-18). The view reports rows as they appear
/// (<see cref="Show"/>) and disappear (<see cref="Hide"/>). The most recently shown row is fetched
/// first, so a fast scroll loads where the user stopped; at most <see cref="Concurrency"/> fetches
/// run at once. A row hidden before its fetch starts is skipped, one hidden during its fetch is
/// cancelled, and a hidden row lets go of its image. The last <see cref="CacheCapacity"/> thumbnails
/// stay in memory by sheet id, so scrolling back shows them without fetching again.
/// </summary>
public sealed class ResultThumbnailLoader : IDisposable
{
  /// <summary>How many thumbnails are fetched at the same time.</summary>
  public const int Concurrency = DocumentViewModel.ThumbnailConcurrency;

  /// <summary>How many thumbnails the cache keeps.</summary>
  public const int CacheCapacity = 200;

  private readonly IScriniumApiClient _apiClient;
  private readonly Lock _gate = new();
  private readonly PageCache _cache = new(CacheCapacity);

  // Rows on screen, and those waiting for a fetch (the last one is fetched next).
  private readonly HashSet<IThumbnailTarget> _shown = new(ReferenceEqualityComparer.Instance);
  private readonly List<IThumbnailTarget> _waiting = new();

  // Fetches on their way, each with its own cancellation (hiding the row cancels it).
  private readonly Dictionary<IThumbnailTarget, CancellationTokenSource> _running = new(ReferenceEqualityComparer.Instance);
  private readonly List<Task> _tasks = new();

  private CancellationTokenSource _resetCancellation = new();

  /// <summary>Creates the loader.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="apiClient"/> is null.</exception>
  public ResultThumbnailLoader(IScriniumApiClient apiClient)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    _apiClient = apiClient;
  }

  /// <summary>How many thumbnails the cache holds.</summary>
  public int CachedCount
  {
    get
    {
      lock (_gate)
      {
        return _cache.Count;
      }
    }
  }

  /// <summary>
  /// A row came on screen: shows its cached thumbnail, or queues its fetch. A row whose fetch failed
  /// in this search isn't fetched again.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
  public void Show(IThumbnailTarget item)
  {
    ArgumentNullException.ThrowIfNull(item);
    lock (_gate)
    {
      if (!_shown.Add(item))
      {
        return;
      }

      if (_cache.TryGet(item.SheetId, out byte[] image))
      {
        item.SetImage(image);
        return;
      }

      // A fetch still running for it is kept; one cancelled when the row was hidden is replaced.
      if (item.HasFailed || (_running.TryGetValue(item, out CancellationTokenSource? running) && !running.IsCancellationRequested))
      {
        return;
      }

      _waiting.Add(item);
      PumpLocked();
    }
  }

  /// <summary>A row left the screen: drops its waiting fetch, cancels a running one, and lets go of its image.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
  public void Hide(IThumbnailTarget item)
  {
    ArgumentNullException.ThrowIfNull(item);
    lock (_gate)
    {
      if (!_shown.Remove(item))
      {
        return;
      }

      _waiting.Remove(item);
      if (_running.TryGetValue(item, out CancellationTokenSource? cancellation))
      {
        cancellation.Cancel();
      }

      item.SetImage(null);
    }
  }

  /// <summary>Returns a cached thumbnail without fetching, e.g. for the preview's placeholder.</summary>
  public bool TryGetCached(Guid sheetId, out byte[] image)
  {
    lock (_gate)
    {
      return _cache.TryGet(sheetId, out image);
    }
  }

  /// <summary>
  /// Forgets every row (a new search, or the list was emptied) and cancels every fetch. The cache stays.
  /// </summary>
  public void Reset()
  {
    lock (_gate)
    {
      _resetCancellation.Cancel();
      _resetCancellation.Dispose();
      _resetCancellation = new CancellationTokenSource();
      _shown.Clear();
      _waiting.Clear();
      _running.Clear();
    }
  }

  /// <summary>Cancels every fetch.</summary>
  public void Dispose()
  {
    lock (_gate)
    {
      _resetCancellation.Cancel();
      _resetCancellation.Dispose();
      _shown.Clear();
      _waiting.Clear();
      _running.Clear();
    }
  }

  /// <summary>Like <see cref="Reset"/>, and empties the cache too (sign-out).</summary>
  public void ResetAndClearCache()
  {
    lock (_gate)
    {
      Reset();
      _cache.Clear();
    }
  }

  /// <summary>Completes when no fetch is running (tests and the live check wait on it).</summary>
  public async Task WhenIdleAsync()
  {
    while (true)
    {
      Task[] tasks;
      lock (_gate)
      {
        _tasks.RemoveAll(t => t.IsCompleted);
        tasks = _tasks.ToArray();
      }

      if (tasks.Length == 0)
      {
        return;
      }

      await Task.WhenAll(tasks);
    }
  }

  private void PumpLocked()
  {
    while (_running.Count < Concurrency && _waiting.Count > 0)
    {
      IThumbnailTarget item = _waiting[^1];
      _waiting.RemoveAt(_waiting.Count - 1);
      CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(_resetCancellation.Token);
      _running[item] = cancellation;
      _tasks.Add(FetchAsync(item, cancellation));
    }
  }

  private async Task FetchAsync(IThumbnailTarget item, CancellationTokenSource cancellation)
  {
    // Runs under the caller's lock until the first await; Lock is reentrant, so a fetch that
    // completes at once (a cached HTTP answer, a test fake) can finish and start the next one.
    try
    {
      byte[] image = await _apiClient.GetThumbnailAsync(item.SheetId, cancellation.Token);
      lock (_gate)
      {
        if (!cancellation.IsCancellationRequested)
        {
          _cache.Add(item.SheetId, image);
          if (_shown.Contains(item))
          {
            item.SetImage(image);
          }
        }
      }
    }
    catch (ScriniumApiException)
    {
      // Not retried in this search; the row keeps its placeholder, and the search itself didn't fail.
      if (!cancellation.IsCancellationRequested)
      {
        item.MarkFailed();
      }
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
      // The row left the screen, or a new search started.
    }
    finally
    {
      lock (_gate)
      {
        if (_running.TryGetValue(item, out CancellationTokenSource? current) && ReferenceEquals(current, cancellation))
        {
          _running.Remove(item);
        }

        cancellation.Dispose();
        PumpLocked();
      }
    }
  }
}