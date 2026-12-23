using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Search;

/// <summary>
/// One online rebuild of the search index (ADMIN-1): a new index is built from PostgreSQL while live changes go to
/// both indexes, then the alias moves to it in one step. A Worker holds it with a lease (<see cref="LockedBy"/>,
/// <see cref="LockedUntil"/>) and saves its progress after every batch, so another Worker resumes it from
/// <see cref="LastKey"/>. At most one is active (<see cref="IsActive"/>) at a time.
/// </summary>
public sealed class SearchIndexRebuild
{
  /// <summary>The longest stored index name.</summary>
  public const int MaxIndexNameLength = 255;

  /// <summary>The longest stored refresh interval.</summary>
  public const int MaxRefreshIntervalLength = 20;

  /// <summary>The longest stored error.</summary>
  public const int MaxErrorLength = 2000;

  /// <summary>The longest stored lease owner.</summary>
  public const int MaxLockedByLength = 200;

  private SearchIndexRebuild()
  {
  }

  /// <summary>The rebuild's id.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>Where it is.</summary>
  public SearchIndexRebuildState State { get; private set; }

  /// <summary>The new concrete index, once created.</summary>
  public string? TargetIndex { get; private set; }

  /// <summary>Primary shards of the new index.</summary>
  public int Shards { get; private set; }

  /// <summary>Replicas the new index gets once copied (it is built with none).</summary>
  public int Replicas { get; private set; }

  /// <summary>The refresh interval the new index gets once copied (it is built without refreshes).</summary>
  public string RefreshInterval { get; private set; } = string.Empty;

  /// <summary>Who asked for it (a person, or a Scrinium process's principal for the command).</summary>
  public Identity RequestedBy { get; private set; } = default!;

  /// <summary>When it was asked for (UTC).</summary>
  public DateTime RequestedAt { get; private set; }

  /// <summary>When the new index was created (UTC).</summary>
  public DateTime? StartedAt { get; private set; }

  /// <summary>When it ended (UTC).</summary>
  public DateTime? FinishedAt { get; private set; }

  /// <summary>The number of sheets to copy, counted when it started.</summary>
  public long Total { get; private set; }

  /// <summary>The number of sheets copied so far.</summary>
  public long Done { get; private set; }

  /// <summary>The last bundle copied (bundles are copied in key order), or <c>null</c> before the first batch.</summary>
  public Identity? LastKey { get; private set; }

  /// <summary>Why it failed, or <c>null</c>.</summary>
  public string? LastError { get; private set; }

  /// <summary><c>true</c> once an admin asked to cancel it while a Worker held it.</summary>
  public bool CancelRequested { get; private set; }

  /// <summary>The Worker holding it, or <c>null</c>.</summary>
  public string? LockedBy { get; private set; }

  /// <summary>When the holder's lease runs out (UTC), or <c>null</c>.</summary>
  public DateTime? LockedUntil { get; private set; }

  /// <summary><c>true</c> while requested, building or finishing.</summary>
  public bool IsActive => IsActiveState(State);

  /// <summary><c>true</c> while the indexer must write to <see cref="TargetIndex"/> as well (building or finishing).</summary>
  public bool WritesToTarget => State is SearchIndexRebuildState.Building or SearchIndexRebuildState.Finishing && TargetIndex is not null;

  /// <summary><c>true</c> for requested, building and finishing.</summary>
  public static bool IsActiveState(SearchIndexRebuildState state) =>
    state is SearchIndexRebuildState.Requested or SearchIndexRebuildState.Building or SearchIndexRebuildState.Finishing;

  /// <summary>A new request.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="shards"/> is below 1 or <paramref name="replicas"/> is negative.</exception>
  /// <exception cref="ArgumentException"><paramref name="refreshInterval"/> is blank.</exception>
  public static SearchIndexRebuild Request(Identity id, int shards, int replicas, string refreshInterval, Identity requestedBy, DateTime requestedAt)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(requestedBy);
    ArgumentOutOfRangeException.ThrowIfLessThan(shards, 1);
    ArgumentOutOfRangeException.ThrowIfNegative(replicas);
    ArgumentException.ThrowIfNullOrWhiteSpace(refreshInterval);
    return new SearchIndexRebuild
    {
      Id = id,
      State = SearchIndexRebuildState.Requested,
      Shards = shards,
      Replicas = replicas,
      RefreshInterval = refreshInterval,
      RequestedBy = requestedBy,
      RequestedAt = requestedAt,
    };
  }

  /// <summary>
  /// Gives the rebuild to <paramref name="worker"/> until <paramref name="until"/>. The repository makes the same
  /// change in one filtered <c>UPDATE</c>, so two Workers can't both take it.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="worker"/> is blank.</exception>
  public void Claim(string worker, DateTime until)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    LockedBy = worker;
    LockedUntil = until;
  }

  /// <summary>Records the target index's name before it is created (the repository saves it first, so a resumed rebuild can delete it).</summary>
  /// <exception cref="ArgumentException"><paramref name="targetIndex"/> is blank.</exception>
  public void NameTarget(string targetIndex)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(targetIndex);
    TargetIndex = targetIndex;
  }

  /// <summary>Moves to <see cref="SearchIndexRebuildState.Building"/> into <paramref name="targetIndex"/>, with <paramref name="total"/> sheets to copy.</summary>
  /// <exception cref="ArgumentException"><paramref name="targetIndex"/> is blank.</exception>
  /// <exception cref="InvalidOperationException">It isn't requested.</exception>
  public void StartBuilding(string targetIndex, long total, DateTime startedAt)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(targetIndex);
    if (State != SearchIndexRebuildState.Requested)
    {
      throw new InvalidOperationException("Only a requested rebuild starts building.");
    }

    TargetIndex = targetIndex;
    State = SearchIndexRebuildState.Building;
    StartedAt = startedAt;
    Total = total;
    Done = 0;
    LastKey = null;
  }

  /// <summary>Records that the backfill has copied <paramref name="done"/> sheets, up to bundle <paramref name="lastKey"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="lastKey"/> is null.</exception>
  public void RecordProgress(long done, Identity lastKey)
  {
    ArgumentNullException.ThrowIfNull(lastKey);
    Done = done;
    LastKey = lastKey;
  }

  /// <summary>Moves to <see cref="SearchIndexRebuildState.Finishing"/>.</summary>
  /// <exception cref="InvalidOperationException">It isn't building.</exception>
  public void StartFinishing()
  {
    if (State != SearchIndexRebuildState.Building)
    {
      throw new InvalidOperationException("Only a building rebuild starts finishing.");
    }

    State = SearchIndexRebuildState.Finishing;
  }

  /// <summary>Ends it as done, failed or cancelled and releases the lease.</summary>
  /// <exception cref="ArgumentException"><paramref name="outcome"/> is an active state.</exception>
  public void Finish(SearchIndexRebuildState outcome, string? errorMessage, DateTime finishedAt)
  {
    if (IsActiveState(outcome))
    {
      throw new ArgumentException("A rebuild finishes as done, failed or cancelled.", nameof(outcome));
    }

    State = outcome;
    LastError = errorMessage is null ? null : TruncateError(errorMessage);
    FinishedAt = finishedAt;
    LockedBy = null;
    LockedUntil = null;
  }

  /// <summary>Records that an admin asked to cancel it.</summary>
  public void RequestCancel() => CancelRequested = true;

  /// <summary>Copied sheets per second since it started, or 0.</summary>
  public double RatePerSecond(DateTime now)
  {
    if (StartedAt is not { } started || Done == 0)
    {
      return 0;
    }

    double seconds = ((FinishedAt ?? now) - started).TotalSeconds;
    return seconds <= 0 ? 0 : Done / seconds;
  }

  /// <summary>Shortens an error to what <see cref="LastError"/> stores.</summary>
  public static string TruncateError(string error)
  {
    ArgumentNullException.ThrowIfNull(error);
    return error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
  }
}