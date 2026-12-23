namespace Scrinium.Infrastructure.Search;

/// <summary>
/// What the Worker last found when it checked the live search index's mapping (ADMIN-1). One per process: the
/// Worker's loop sets it, the indexer, its gate and the index-mapping health check read it.
/// </summary>
public sealed class SearchMappingState
{
  private readonly Lock _gate = new();
  private SearchMappingStatus _status;
  private string? _problem;

  /// <summary>The last result.</summary>
  public SearchMappingStatus Status
  {
    get
    {
      lock (_gate)
      {
        return _status;
      }
    }
  }

  /// <summary>Why the mapping is out of date, or <c>null</c>.</summary>
  public string? Problem
  {
    get
    {
      lock (_gate)
      {
        return _problem;
      }
    }
  }

  /// <summary>Records that every field matches.</summary>
  public void SetUpToDate()
  {
    lock (_gate)
    {
      _status = SearchMappingStatus.UpToDate;
      _problem = null;
    }
  }

  /// <summary>Records that a field differs. Returns <c>true</c> when this is news (it wasn't out of date before).</summary>
  /// <exception cref="ArgumentException"><paramref name="problem"/> is blank.</exception>
  public bool SetOutOfDate(string problem)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(problem);
    lock (_gate)
    {
      bool news = _status != SearchMappingStatus.OutOfDate;
      _status = SearchMappingStatus.OutOfDate;
      _problem = problem;
      return news;
    }
  }
}