using System.Globalization;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.DocumentGenerator.Load;

/// <summary>
/// Sends searches as the desktop does (ADMIN-4): the first page, then the filter counts, and sometimes the next page and
/// the documents like the first hit. Searches start when <see cref="SearchLoadPlan"/> says they are due; those that can't
/// start because too many are running are skipped and counted as "behind", never queued.
/// </summary>
public sealed class SearchLoadRunner
{
  /// <summary>How often a progress line is printed.</summary>
  public static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(10);

  /// <summary>How long the searches still running at the end may take.</summary>
  public static readonly TimeSpan FinishTimeout = TimeSpan.FromSeconds(10);

  /// <summary>The share of failed requests above which the run fails.</summary>
  public const double MaxFailedShare = 0.01;

  // How often due searches are started: short, so a high rate is spread out instead of sent in bursts.
  private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);

  private readonly IReadOnlyList<IScriniumApiClient> _clients;
  private readonly SearchLoadPlan _plan;
  private readonly SearchQueryMix _mix;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;
  private readonly Lock _lock = new();
  private long _requests;
  private long _failed;
  private double _answeredMs;
  private bool _reached;
  private string? _unreachable;

  /// <summary>Creates the runner; use it for one run.</summary>
  /// <param name="clients">One client per dev user; the searches take turns.</param>
  /// <param name="plan">When to search.</param>
  /// <param name="mix">What to search for.</param>
  /// <param name="time">The clock.</param>
  /// <param name="output">Where the progress goes.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="clients"/> is empty.</exception>
  public SearchLoadRunner(IReadOnlyList<IScriniumApiClient> clients, SearchLoadPlan plan, SearchQueryMix mix, TimeProvider time, TextWriter output)
  {
    ArgumentNullException.ThrowIfNull(clients);
    ArgumentNullException.ThrowIfNull(plan);
    ArgumentNullException.ThrowIfNull(mix);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(output);
    if (clients.Count == 0)
    {
      throw new ArgumentException("At least one client is needed.", nameof(clients));
    }

    _clients = clients;
    _plan = plan;
    _mix = mix;
    _time = time;
    _output = output;
  }

  /// <summary>Searches for <paramref name="duration"/>, or until <paramref name="ct"/> is cancelled (the normal end of a demo).</summary>
  /// <returns>
  /// The exit code: 0 when at most <see cref="MaxFailedShare"/> of the requests failed, 1 when more did or when the API
  /// couldn't be reached at the start.
  /// </returns>
  public async Task<int> RunAsync(TimeSpan duration, CancellationToken ct)
  {
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
    List<Task> running = [];
    long started = 0;
    long behind = 0;
    TimeSpan nextProgress = ProgressInterval;
    long start = _time.GetTimestamp();

    // Not ct: Ctrl+C lets the running searches finish.
    using (CancellationTokenSource actions = new())
    {
      while (!ct.IsCancellationRequested)
      {
        TimeSpan elapsed = _time.GetElapsedTime(start);
        await RemoveFinishedAsync(running);
        for (long due = _plan.DueBy(elapsed < duration ? elapsed : duration); started + behind < due;)
        {
          if (running.Count(t => !t.IsCompleted) >= _plan.MaxInFlight)
          {
            behind = due - started;
            break;
          }

          running.Add(ActAsync(_clients[(int)(started % _clients.Count)], _mix.Next(), actions.Token));
          started++;
        }

        if (elapsed >= nextProgress)
        {
          await _output.WriteLineAsync(Line(_time.GetLocalNow().ToString("HH:mm:ss", CultureInfo.InvariantCulture), started, behind, running.Count(t => !t.IsCompleted)));
          while (nextProgress <= elapsed)
          {
            nextProgress += ProgressInterval;
          }
        }

        if (elapsed >= duration || UnreachableReason() is not null)
        {
          break;
        }

        try
        {
          await Task.Delay(Tick, _time, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
          // Ctrl+C: finish below.
        }
      }

      await FinishAsync(running, actions);
    }

    if (UnreachableReason() is { } reason)
    {
      await _output.WriteLineAsync("The API did not answer: " + reason);
      await _output.WriteLineAsync("Start the stack (docker/up.ps1) and the API (dotnet run --project src/Scrinium.API --launch-profile http).");
      return 1;
    }

    await _output.WriteLineAsync(Line("Finished", started, behind, 0));
    lock (_lock)
    {
      return _failed > _requests * MaxFailedShare ? 1 : 0;
    }
  }

  // Awaits the finished ones, so an unexpected exception ends the run instead of getting lost.
  private static async Task RemoveFinishedAsync(List<Task> running)
  {
    foreach (Task task in running.Where(t => t.IsCompleted).ToList())
    {
      running.Remove(task);
      await task;
    }
  }

  private async Task FinishAsync(List<Task> running, CancellationTokenSource actions)
  {
    Task all = Task.WhenAll(running);
    if (UnreachableReason() is null)
    {
      try
      {
        await all.WaitAsync(FinishTimeout, _time, CancellationToken.None);
        return;
      }
      catch (TimeoutException)
      {
        // Cut them off below.
      }
    }

    await actions.CancelAsync();
    await all;
  }

  // What the desktop does for one search. A failed step doesn't stop the later ones that can do without its answer.
  private async Task ActAsync(IScriniumApiClient client, SearchAction action, CancellationToken ct)
  {
    try
    {
      SearchPage? page = await SendAsync(() => client.SearchAsync(action.Query, SearchFilters.None, action.Sort, 0, SearchViewModel.PageSize, ct));
      if (UnreachableReason() is not null)
      {
        return;
      }

      int facetLimit = FacetOptions.Limit(false);
      await SendAsync(() => client.GetSearchFacetsAsync(action.Query, SearchFilters.None, new FacetLimits(facetLimit, facetLimit, facetLimit), ct));
      if (action.LoadsNextPage && page?.Total > SearchViewModel.PageSize)
      {
        await SendAsync(() => client.SearchAsync(action.Query, SearchFilters.None, action.Sort, SearchViewModel.PageSize, SearchViewModel.PageSize, ct));
      }

      if (action.OpensSimilar && page?.Hits.Count > 0)
      {
        await SendAsync(() => client.GetSimilarAsync(page.Hits[0].BundleId, IScriniumApiClient.SimilarLimit, ct));
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Cut off at the end of the run.
    }
  }

  // Times and counts one request; null when it failed.
  private async Task<T?> SendAsync<T>(Func<Task<T>> request)
    where T : class
  {
    long start = _time.GetTimestamp();
    try
    {
      T answer = await request();
      TimeSpan elapsed = _time.GetElapsedTime(start);
      lock (_lock)
      {
        _reached = true;
        _requests++;
        _answeredMs += elapsed.TotalMilliseconds;
      }

      return answer;
    }
    catch (ScriniumApiException exception)
    {
      lock (_lock)
      {
        _requests++;
        _failed++;
        if (exception.StatusCode is not null)
        {
          _reached = true;
        }
        else if (!_reached)
        {
          _unreachable ??= exception.Message;
        }
      }

      return null;
    }
  }

  private string? UnreachableReason()
  {
    lock (_lock)
    {
      return _unreachable;
    }
  }

  private string Line(string head, long started, long behind, int inFlight)
  {
    lock (_lock)
    {
      long answered = _requests - _failed;
      string average = answered == 0 ? "no average yet" : string.Format(CultureInfo.InvariantCulture, "{0:0} ms average", _answeredMs / answered);
      return string.Format(
        CultureInfo.InvariantCulture,
        "{0}  actions {1} · requests {2} · failed {3} · behind {4} · in flight {5} · {6} (seen by this tool)",
        head,
        started,
        _requests,
        _failed,
        behind,
        inFlight,
        average);
    }
  }
}