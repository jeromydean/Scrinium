namespace Scrinium.Infrastructure.Health;

/// <summary>
/// What this process is busy with, for its heartbeat (ADMIN-1), e.g. "Rebuilding the search index" or "2 jobs".
/// One per process (a singleton); safe to use from several threads.
/// </summary>
public sealed class CurrentWork
{
  private readonly Lock _lock = new();
  private string? _activity;
  private int _jobs;

  /// <summary>The description for the heartbeat, or <c>null</c> when idle.</summary>
  public string? Describe()
  {
    lock (_lock)
    {
      string? jobs = _jobs switch
      {
        0 => null,
        1 => "1 job",
        _ => _jobs.ToString(System.Globalization.CultureInfo.InvariantCulture) + " jobs",
      };
      return (_activity, jobs) switch
      {
        (null, null) => null,
        (null, { } j) => j,
        ({ } a, null) => a,
        ({ } a, { } j) => a + "; " + j,
      };
    }
  }

  /// <summary>Sets the activity (e.g. "Rebuilding the search index"), or clears it with <c>null</c>.</summary>
  public void SetActivity(string? activity)
  {
    lock (_lock)
    {
      _activity = string.IsNullOrWhiteSpace(activity) ? null : activity;
    }
  }

  /// <summary>Counts a job as running until the returned scope is disposed.</summary>
  public IDisposable BeginJob()
  {
    lock (_lock)
    {
      _jobs++;
    }

    return new JobScope(this);
  }

  private void EndJob()
  {
    lock (_lock)
    {
      _jobs = Math.Max(0, _jobs - 1);
    }
  }

  private sealed class JobScope(CurrentWork owner) : IDisposable
  {
    private int _disposed;

    public void Dispose()
    {
      if (Interlocked.Exchange(ref _disposed, 1) == 0)
      {
        owner.EndJob();
      }
    }
  }
}