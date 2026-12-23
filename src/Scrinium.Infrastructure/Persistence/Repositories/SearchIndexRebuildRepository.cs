using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="ISearchIndexRebuildRepository"/> (ADMIN-1). A running Worker's changes
/// are single <c>UPDATE</c>s filtered by its lease, so a Worker whose lease ran out changes nothing.
/// </summary>
public sealed class SearchIndexRebuildRepository : ISearchIndexRebuildRepository
{
  private static readonly SearchIndexRebuildState[] ActiveStates =
    [SearchIndexRebuildState.Requested, SearchIndexRebuildState.Building, SearchIndexRebuildState.Finishing];

  private readonly ScriniumDbContext _dbContext;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchIndexRebuildRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, IRequestOrigin origin, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public async Task<SearchIndexRebuild?> RequestAsync(int shards, int replicas, string refreshInterval, CancellationToken ct = default)
  {
    if (await Active().AnyAsync(ct))
    {
      return null;
    }

    DateTimeOffset now = _timeProvider.GetUtcNow();
    Core.Audit.Actor actor = await _origin.GetActorAsync(ct);
    SearchIndexRebuild rebuild = SearchIndexRebuild.Request(_idGenerator.NewId(), shards, replicas, refreshInterval, actor.PrincipalId, now.UtcDateTime);
    await _dbContext.SearchIndexRebuilds.AddAsync(rebuild, ct);
    await _dbContext.OutboxMessages.AddAsync(
      new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.SearchIndexRebuildRequested, OutboxPayload.ForEntity(rebuild.Id), now.UtcDateTime, actor, now),
      ct);
    try
    {
      await _dbContext.SaveChangesAsync(ct);
    }
    catch (DbUpdateException)
    {
      // Another admin's request got in first (the partial unique index on PostgreSQL).
      _dbContext.ChangeTracker.Clear();
      return null;
    }

    _dbContext.Entry(rebuild).State = EntityState.Detached;
    return rebuild;
  }

  /// <inheritdoc />
  public Task<SearchIndexRebuild?> GetActiveAsync(CancellationToken ct = default) =>
    Active().AsNoTracking().FirstOrDefaultAsync(ct);

  /// <inheritdoc />
  public Task<SearchIndexRebuild?> GetAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);
    return _dbContext.SearchIndexRebuilds.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<SearchIndexRebuild>> ListRecentAsync(int count, CancellationToken ct = default)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
    return await _dbContext.SearchIndexRebuilds.AsNoTracking()
      .OrderByDescending(r => r.RequestedAt)
      .Take(count)
      .ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task<SearchIndexRebuild?> ClaimAsync(string worker, TimeSpan lease, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    DateTime now = Now();
    SearchIndexRebuild? candidate = await Active().AsNoTracking()
      .Where(r => r.LockedUntil == null || r.LockedUntil < now)
      .FirstOrDefaultAsync(ct);
    if (candidate is null)
    {
      return null;
    }

    int claimed = await _dbContext.SearchIndexRebuilds
      .Where(r => r.Id == candidate.Id && ActiveStates.Contains(r.State) && (r.LockedUntil == null || r.LockedUntil < now))
      .ExecuteUpdateAsync(u => u.SetProperty(r => r.LockedBy, worker).SetProperty(r => r.LockedUntil, now + lease), ct);
    return claimed == 1 ? await GetAsync(candidate.Id, ct) : null;
  }

  /// <inheritdoc />
  public async Task<bool> SetTargetAsync(Identity id, string worker, string targetIndex, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(targetIndex);
    return await Held(id, worker, Now()).ExecuteUpdateAsync(u => u.SetProperty(r => r.TargetIndex, targetIndex), ct) == 1;
  }

  /// <inheritdoc />
  public async Task<bool> StartBuildingAsync(Identity id, string worker, long total, CancellationToken ct = default)
  {
    DateTime now = Now();
    return await Held(id, worker, now)
      .Where(r => r.State == SearchIndexRebuildState.Requested)
      .ExecuteUpdateAsync(
        u => u.SetProperty(r => r.State, SearchIndexRebuildState.Building)
          .SetProperty(r => r.StartedAt, now)
          .SetProperty(r => r.Total, total)
          .SetProperty(r => r.Done, 0L)
          .SetProperty(r => r.LastKey, (Identity?)null),
        ct) == 1;
  }

  /// <inheritdoc />
  public async Task<SearchIndexRebuild?> SaveProgressAsync(Identity id, string worker, long done, Identity lastKey, TimeSpan lease, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(lastKey);
    DateTime now = Now();
    int saved = await Held(id, worker, now).ExecuteUpdateAsync(
      u => u.SetProperty(r => r.Done, done).SetProperty(r => r.LastKey, lastKey).SetProperty(r => r.LockedUntil, now + lease),
      ct);
    return saved == 1 ? await GetAsync(id, ct) : null;
  }

  /// <inheritdoc />
  public async Task<SearchIndexRebuild?> RenewAsync(Identity id, string worker, TimeSpan lease, CancellationToken ct = default)
  {
    DateTime now = Now();
    int renewed = await Held(id, worker, now).ExecuteUpdateAsync(u => u.SetProperty(r => r.LockedUntil, now + lease), ct);
    return renewed == 1 ? await GetAsync(id, ct) : null;
  }

  /// <inheritdoc />
  public async Task<bool> StartFinishingAsync(Identity id, string worker, CancellationToken ct = default) =>
    await Held(id, worker, Now())
      .Where(r => r.State == SearchIndexRebuildState.Building)
      .ExecuteUpdateAsync(u => u.SetProperty(r => r.State, SearchIndexRebuildState.Finishing), ct) == 1;

  /// <inheritdoc />
  public async Task<bool> FinishAsync(Identity id, string worker, SearchIndexRebuildState outcome, string? errorMessage, CancellationToken ct = default)
  {
    if (SearchIndexRebuild.IsActiveState(outcome))
    {
      throw new ArgumentException("A rebuild finishes as done, failed or cancelled.", nameof(outcome));
    }

    DateTimeOffset at = _timeProvider.GetUtcNow();
    DateTime now = at.UtcDateTime;
    string? stored = errorMessage is null ? null : SearchIndexRebuild.TruncateError(errorMessage);
    await using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      int finished = await Held(id, worker, now).ExecuteUpdateAsync(
        u => u.SetProperty(r => r.State, outcome)
          .SetProperty(r => r.FinishedAt, now)
          .SetProperty(r => r.LastError, stored)
          .SetProperty(r => r.LockedBy, (string?)null)
          .SetProperty(r => r.LockedUntil, (DateTime?)null),
        ct);
      if (finished != 1)
      {
        return false;
      }

      string payload = OutboxPayload.For(new FinishedPayload(id.Value, outcome.ToString(), stored));
      await _dbContext.OutboxMessages.AddAsync(
        new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.SearchIndexRebuildFinished, payload, now, await _origin.GetActorAsync(ct), at),
        ct);
      await _dbContext.SaveChangesAsync(ct);
      await transaction.CommitAsync(ct);
      return true;
    }
  }

  /// <inheritdoc />
  public async Task<SearchIndexCancelResult> RequestCancelAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);
    SearchIndexRebuild? rebuild = await GetAsync(id, ct);
    if (rebuild is null)
    {
      return SearchIndexCancelResult.NotFound;
    }

    if (!rebuild.IsActive)
    {
      return SearchIndexCancelResult.NotActive;
    }

    DateTimeOffset at = _timeProvider.GetUtcNow();
    DateTime now = at.UtcDateTime;
    await using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      // Not started and not held: nothing to delete, so it ends now. Otherwise the holder (or the next claimer) ends it.
      int cancelledNow = await _dbContext.SearchIndexRebuilds
        .Where(r => r.Id == id && r.State == SearchIndexRebuildState.Requested && r.TargetIndex == null && (r.LockedUntil == null || r.LockedUntil < now))
        .ExecuteUpdateAsync(
          u => u.SetProperty(r => r.State, SearchIndexRebuildState.Cancelled).SetProperty(r => r.CancelRequested, true).SetProperty(r => r.FinishedAt, now),
          ct);
      int flagged = cancelledNow == 1
        ? 1
        : await _dbContext.SearchIndexRebuilds
          .Where(r => r.Id == id && ActiveStates.Contains(r.State))
          .ExecuteUpdateAsync(u => u.SetProperty(r => r.CancelRequested, true), ct);
      if (flagged == 0)
      {
        return SearchIndexCancelResult.NotActive;
      }

      await _dbContext.OutboxMessages.AddAsync(
        new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.SearchIndexRebuildCancelled, OutboxPayload.ForEntity(id), now, await _origin.GetActorAsync(ct), at),
        ct);
      await _dbContext.SaveChangesAsync(ct);
      await transaction.CommitAsync(ct);
      return cancelledNow == 1 ? SearchIndexCancelResult.Cancelled : SearchIndexCancelResult.CancelRequested;
    }
  }

  private IQueryable<SearchIndexRebuild> Active() =>
    _dbContext.SearchIndexRebuilds.Where(r => ActiveStates.Contains(r.State)).OrderBy(r => r.RequestedAt);

  // The row while worker still holds a live lease on it.
  private IQueryable<SearchIndexRebuild> Held(Identity id, string worker, DateTime now)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    return _dbContext.SearchIndexRebuilds.Where(r => r.Id == id && r.LockedBy == worker && r.LockedUntil >= now);
  }

  private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;

  private sealed record FinishedPayload(Guid Id, string Outcome, string? Error);
}