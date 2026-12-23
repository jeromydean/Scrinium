using Microsoft.EntityFrameworkCore.Storage;
using Scrinium.Core.Access;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services;

/// <summary>EF Core implementation of <see cref="IBundleAccessService"/>.</summary>
public sealed class BundleAccessService : IBundleAccessService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IBundleRepository _bundleRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IPrincipalRepository _principalRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public BundleAccessService(
    ScriniumDbContext dbContext,
    IBundleRepository bundleRepository,
    IAclRepository aclRepository,
    IPrincipalRepository principalRepository,
    IOutboxRepository outboxRepository,
    IIdGenerator idGenerator,
    IRequestOrigin origin,
    TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(aclRepository);
    ArgumentNullException.ThrowIfNull(principalRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _bundleRepository = bundleRepository;
    _aclRepository = aclRepository;
    _principalRepository = principalRepository;
    _outboxRepository = outboxRepository;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public async Task<BundleAccessResult> GetAsync(Identity bundleId, AccessCaller caller, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(caller);

    if (await _bundleRepository.GetByIdAsync(bundleId, ct) is null)
    {
      return BundleAccessResult.Of(BundleAccessStatus.NotFound);
    }

    IReadOnlyList<Acl> entries = await _aclRepository.GetEntriesAsync(bundleId, ct);
    BundleAccessStatus status = Check(entries, caller);
    return status == BundleAccessStatus.Ok ? new BundleAccessResult(status, entries) : BundleAccessResult.Of(status);
  }

  /// <inheritdoc />
  public async Task<BundleAccessResult> ReplaceAsync(Identity bundleId, AccessCaller caller, IReadOnlyList<AclEditRequestEntry> entries, IReadOnlyCollection<string> removed, IReadOnlyCollection<Identity> removedRows, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(caller);
    ArgumentNullException.ThrowIfNull(entries);
    ArgumentNullException.ThrowIfNull(removed);
    ArgumentNullException.ThrowIfNull(removedRows);

    if (!await AllArePeopleOrGroupsAsync(entries.Select(e => e.Token).ToList(), ct))
    {
      return BundleAccessResult.Of(BundleAccessStatus.UnknownPrincipal);
    }

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      // Lock the bundle, so two edits can't both remove "the other" last Manage entry.
      try
      {
        await _bundleRepository.LockAsync(bundleId, ct);
      }
      catch (KeyNotFoundException)
      {
        return BundleAccessResult.Of(BundleAccessStatus.NotFound);
      }

      IReadOnlyList<Acl> current = await _aclRepository.GetEntriesAsync(bundleId, ct);
      BundleAccessStatus status = Check(current, caller);
      if (status != BundleAccessStatus.Ok)
      {
        return BundleAccessResult.Of(status);
      }

      // Rows named by id: direct rows go by token, tag rows by their grant (AclEdit refuses a tag grant's).
      HashSet<Identity> rowIds = [.. removedRows];
      List<string> removedTokens = [.. removed];
      List<Identity> removedGrants = [];
      foreach (Acl row in current.Where(r => rowIds.Contains(r.Id)))
      {
        if (row.SourceRuleId is { } ruleId)
        {
          removedGrants.Add(ruleId);
        }
        else if (!removedTokens.Contains(row.PrincipalToken, StringComparer.Ordinal))
        {
          removedTokens.Add(row.PrincipalToken);
        }
      }

      AclEditResult edit = AclEdit.Apply(current.Select(a => a.ToEntry()).ToList(), entries, removedTokens, removedGrants);
      if (edit.Error is { } error)
      {
        return new BundleAccessResult(BundleAccessStatus.Refused, [], error, edit.TagId);
      }

      DateTimeOffset now = _timeProvider.GetUtcNow();
      if (await _aclRepository.ReplaceAsync(bundleId, edit.Entries, now, caller.PrincipalId, ct))
      {
        // The index copies the bundle's tokens onto each sheet; the second event is the audit record.
        string payload = OutboxPayload.ForEntity(bundleId);
        Actor actor = await _origin.GetActorAsync(ct);
        await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.BundleIndexed, payload, now.UtcDateTime, actor, now), ct);
        await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.BundleAccessChanged, payload, now.UtcDateTime, actor, now), ct);
      }

      IReadOnlyList<Acl> after = await _aclRepository.GetEntriesAsync(bundleId, ct);
      await transaction.CommitAsync(ct);
      return new BundleAccessResult(BundleAccessStatus.Ok, after);
    }
  }

  // Not visible → not found, as for reading; visible without Manage → forbidden; access.manage-any repairs any.
  private static BundleAccessStatus Check(IReadOnlyList<Acl> entries, AccessCaller caller)
  {
    if (caller.ManageAny)
    {
      return BundleAccessStatus.Ok;
    }

    AccessLevel? level = AccessDecision.LevelFor(entries.Select(a => a.ToEntry()), caller.Tokens);
    if (level is null)
    {
      return BundleAccessStatus.NotFound;
    }

    return AccessDecision.Allows(level, AccessLevel.Manage) ? BundleAccessStatus.Ok : BundleAccessStatus.Forbidden;
  }

  // ACL entries name people and groups; roles and services never get one.
  private async Task<bool> AllArePeopleOrGroupsAsync(IReadOnlyList<string> tokens, CancellationToken ct)
  {
    Dictionary<Identity, PrincipalKind> wanted = [];
    foreach (string token in tokens)
    {
      if (!PrincipalTokens.TryParse(token, out PrincipalKind kind, out Identity id) || kind is not (PrincipalKind.User or PrincipalKind.Group))
      {
        return false;
      }

      wanted[id] = kind;
    }

    if (wanted.Count == 0)
    {
      return true;
    }

    IReadOnlyList<Principal> found = await _principalRepository.GetByIdsAsync(wanted.Keys.ToList(), ct);
    return found.Count == wanted.Count && found.All(p => wanted.TryGetValue(p.Id, out PrincipalKind kind) && kind == p.Kind);
  }
}