using Microsoft.EntityFrameworkCore.Storage;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services;

/// <summary>EF Core implementation of <see cref="IAccessTagReapplyService"/>.</summary>
public sealed class AccessTagReapplyService : IAccessTagReapplyService
{
  /// <summary>How many bundles are loaded at a time.</summary>
  public const int PageSize = 100;

  private readonly ScriniumDbContext _dbContext;
  private readonly IBundleRepository _bundleRepository;
  private readonly IAccessTagRepository _accessTagRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IIdGenerator _idGenerator;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public AccessTagReapplyService(
    ScriniumDbContext dbContext,
    IBundleRepository bundleRepository,
    IAccessTagRepository accessTagRepository,
    IAclRepository aclRepository,
    IOutboxRepository outboxRepository,
    IIdGenerator idGenerator,
    TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(accessTagRepository);
    ArgumentNullException.ThrowIfNull(aclRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _bundleRepository = bundleRepository;
    _accessTagRepository = accessTagRepository;
    _aclRepository = aclRepository;
    _outboxRepository = outboxRepository;
    _idGenerator = idGenerator;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public async Task<int> ReapplyAsync(Identity tagId, Identity ruleChangeId, Actor actor, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tagId);
    ArgumentNullException.ThrowIfNull(ruleChangeId);
    ArgumentNullException.ThrowIfNull(actor);

    // The ids only, then a page of bundles at a time: a tag carried by many documents never loads them all at once.
    IReadOnlyList<Identity> bundleIds = await _accessTagRepository.ListBundlesCarryingAsync(tagId, ct);
    int changed = 0;
    foreach (Identity[] page in bundleIds.Chunk(PageSize))
    {
      foreach (Identity bundleId in page)
      {
        if (await ReapplyOneAsync(bundleId, tagId, ruleChangeId, actor, ct))
        {
          changed++;
        }
      }

      _dbContext.ChangeTracker.Clear();
    }

    return changed;
  }

  // One bundle in its own transaction under its lock. The rule is read inside it, so the bundle gets the grants as
  // they are now even when another edit landed meanwhile.
  private async Task<bool> ReapplyOneAsync(Identity bundleId, Identity tagId, Identity ruleChangeId, Actor actor, CancellationToken ct)
  {
    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      try
      {
        await _bundleRepository.LockAsync(bundleId, ct);
      }
      catch (KeyNotFoundException)
      {
        return false;
      }

      Bundle? bundle = await _bundleRepository.GetByIdAsync(bundleId, ct);
      if (bundle is null || !bundle.TagIds.Contains(tagId) || (await _accessTagRepository.GetRulesAsync([tagId], ct)).GetValueOrDefault(tagId) is not { } rule)
      {
        return false;
      }

      IReadOnlyList<AccessEntry> rows = (await _aclRepository.GetEntriesAsync(bundleId, ct)).Select(a => a.ToEntry()).ToList();
      AccessRowChange change = AccessTagRows.Reconcile(rule, rows);
      if (!change.Changed)
      {
        return false;
      }

      DateTimeOffset now = _timeProvider.GetUtcNow();
      await _aclRepository.ReplaceAsync(bundleId, change.Entries, now, actor.PrincipalId, ct);
      BundleAccessChange payload = new(
        bundleId.Value,
        tagId.Value,
        BundleAccessCause.RuleChanged,
        change.Added.Select(AclRowValues.From).ToList(),
        change.Removed.Select(AclRowValues.From).ToList(),
        ruleChangeId.Value);
      await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.BundleAccessChanged, OutboxPayload.For(payload), now.UtcDateTime, actor, now), ct);
      await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundleId), now.UtcDateTime, actor, now), ct);
      await transaction.CommitAsync(ct);
      return true;
    }
  }
}