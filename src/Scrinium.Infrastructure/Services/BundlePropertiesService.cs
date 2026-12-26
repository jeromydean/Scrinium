using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Scrinium.Core.Access;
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

/// <summary>EF Core implementation of <see cref="IBundlePropertiesService"/>.</summary>
public sealed class BundlePropertiesService : IBundlePropertiesService
{
  /// <summary>The message for an unknown or archived document type.</summary>
  public const string BadDocumentTypeMessage = "The document type doesn't exist or is archived.";

  /// <summary>The message for adding an archived tag.</summary>
  public const string ArchivedTagMessage = "The tag is archived; restore it in Settings → Tags to use it again.";

  /// <summary>The message for a status the document's type doesn't use, or one that is archived or unknown.</summary>
  public const string BadStatusMessage = "The document's type doesn't use this status.";

  /// <summary>The message for an assignee that isn't an existing user or group.</summary>
  public const string BadAssigneeMessage = "A document can be assigned only to an existing user or group.";

  private readonly ScriniumDbContext _dbContext;
  private readonly IBundleRepository _bundleRepository;
  private readonly ITagRepository _tagRepository;
  private readonly IAccessTagRepository _accessTagRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IDocumentTypeRepository _documentTypeRepository;
  private readonly IStatusRepository _statusRepository;
  private readonly IPrincipalRepository _principalRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public BundlePropertiesService(
    ScriniumDbContext dbContext,
    IBundleRepository bundleRepository,
    ITagRepository tagRepository,
    IAccessTagRepository accessTagRepository,
    IAclRepository aclRepository,
    IDocumentTypeRepository documentTypeRepository,
    IStatusRepository statusRepository,
    IPrincipalRepository principalRepository,
    IOutboxRepository outboxRepository,
    IIdGenerator idGenerator,
    IRequestOrigin origin,
    TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(tagRepository);
    ArgumentNullException.ThrowIfNull(accessTagRepository);
    ArgumentNullException.ThrowIfNull(aclRepository);
    ArgumentNullException.ThrowIfNull(documentTypeRepository);
    ArgumentNullException.ThrowIfNull(statusRepository);
    ArgumentNullException.ThrowIfNull(principalRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _bundleRepository = bundleRepository;
    _tagRepository = tagRepository;
    _accessTagRepository = accessTagRepository;
    _aclRepository = aclRepository;
    _documentTypeRepository = documentTypeRepository;
    _statusRepository = statusRepository;
    _principalRepository = principalRepository;
    _outboxRepository = outboxRepository;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public Task<BundleEditResult> UpdateAsync(Identity bundleId, AccessCaller caller, long expectedVersion, BundlePropertiesChange change, CancellationToken ct = default) =>
    UpdateCoreAsync(bundleId, caller, expectedVersion, change, ct);

  /// <inheritdoc />
  public Task<BundleEditResult> UpdateUncheckedAsync(Identity bundleId, AccessCaller caller, BundlePropertiesChange change, CancellationToken ct = default) =>
    UpdateCoreAsync(bundleId, caller, null, change, ct);

  /// <inheritdoc />
  public Task<BundleEditResult> AddTagAsync(Identity bundleId, AccessCaller caller, Identity tagId, CancellationToken ct = default) =>
    ChangeTagAsync(bundleId, caller, tagId, TagChange.Add, ct);

  /// <inheritdoc />
  public Task<BundleEditResult> RemoveTagAsync(Identity bundleId, AccessCaller caller, Identity tagId, CancellationToken ct = default) =>
    ChangeTagAsync(bundleId, caller, tagId, TagChange.Remove, ct);

  private async Task<BundleEditResult> UpdateCoreAsync(Identity bundleId, AccessCaller caller, long? expectedVersion, BundlePropertiesChange change, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(caller);
    ArgumentNullException.ThrowIfNull(change);

    if (change.SetsTitle && TitleRules.Validate(change.Title) is { } titleError)
    {
      return BundleEditResult.Refused(BundleEditStatus.Invalid, titleError);
    }

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      (Bundle? bundle, BundleEditResult? refused) = await LockForWriteAsync(bundleId, caller, ct);
      if (bundle is null)
      {
        return refused ?? BundleEditResult.Refused(BundleEditStatus.NotFound);
      }

      if (expectedVersion is { } expected && expected != bundle.PropertiesVersion)
      {
        return new BundleEditResult(BundleEditStatus.Conflict, BundleProperties.Of(bundle), [], false, null);
      }

      // Setting the type it already has is a no-op even if that type was archived since.
      if (change.SetsDocumentType && change.DocumentTypeId is { } typeId && typeId != bundle.DocumentTypeId
        && await _documentTypeRepository.GetAsync(typeId, ct) is not { IsArchived: false })
      {
        return BundleEditResult.Refused(BundleEditStatus.Invalid, BadDocumentTypeMessage);
      }

      // A new type decides the status unless the same save sets one, which must then belong to the new type.
      Identity? newTypeId = change.SetsDocumentType ? change.DocumentTypeId : bundle.DocumentTypeId;
      bool typeChanges = newTypeId != bundle.DocumentTypeId;
      if (typeChanges && !change.SetsStatus)
      {
        change = change with { SetsStatus = true, StatusId = StatusRules.AfterTypeChange(bundle.StatusId, await _statusRepository.ListForTypeAsync(newTypeId, ct)) };
      }
      else if (change.SetsStatus && change.StatusId is { } statusId && (typeChanges || statusId != bundle.StatusId)
        && !StatusRules.CanPick(statusId, await _statusRepository.ListForTypeAsync(newTypeId, ct)))
      {
        return BundleEditResult.Refused(BundleEditStatus.Invalid, BadStatusMessage);
      }

      if (change.SetsAssignedTo && change.AssignedToId is { } assigneeId && assigneeId != bundle.AssignedToId
        && !(await _principalRepository.GetByIdsAsync([assigneeId], ct)).Any(p => AssigneeAccess.CanBeAssigned(p.Kind)))
      {
        return BundleEditResult.Refused(BundleEditStatus.Invalid, BadAssigneeMessage);
      }

      DateTimeOffset now = _timeProvider.GetUtcNow();
      IReadOnlyList<PropertyChange> changes = bundle.ChangeProperties(change, now, caller.PrincipalId);
      if (changes.Count > 0)
      {
        await _bundleRepository.UpdateAsync(bundle, ct);
        Actor actor = await _origin.GetActorAsync(ct);
        await AddAsync(OutboxMessageTypes.BundlePropertiesChanged, OutboxPayload.For(new BundlePropertiesChanged(bundleId.Value, bundle.PropertiesVersion, changes)), actor, now, ct);
        await AddAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundleId), actor, now, ct);
      }

      await transaction.CommitAsync(ct);
      return new BundleEditResult(BundleEditStatus.Ok, BundleProperties.Of(bundle), changes, changes.Count > 0, null);
    }
  }

  private async Task<BundleEditResult> ChangeTagAsync(Identity bundleId, AccessCaller caller, Identity tagId, TagChange change, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(tagId);
    BundleTagsResult result = change == TagChange.Add
      ? await ChangeTagsAsync(bundleId, caller, [tagId], [], ct)
      : await ChangeTagsAsync(bundleId, caller, [], [tagId], ct);
    return result.Status == BundleEditStatus.Ok
      ? new BundleEditResult(BundleEditStatus.Ok, null, [], result.Changed, null)
      : BundleEditResult.Refused(result.Status, result.Message);
  }

  /// <inheritdoc />
  public async Task<BundleTagsResult> ChangeTagsAsync(Identity bundleId, AccessCaller caller, IReadOnlyCollection<Identity> add, IReadOnlyCollection<Identity> remove, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(caller);
    ArgumentNullException.ThrowIfNull(add);
    ArgumentNullException.ThrowIfNull(remove);
    if (add.Intersect(remove).Any())
    {
      throw new ArgumentException("A tag can't be both added and removed.", nameof(remove));
    }

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      (Bundle? bundle, BundleEditResult? refused) = await LockForWriteAsync(bundleId, caller, ct, checkWrite: false);
      if (bundle is null)
      {
        return BundleTagsResult.Refused(refused?.Status ?? BundleEditStatus.NotFound, refused?.Message);
      }

      List<Identity> wanted = add.Concat(remove).Distinct().ToList();
      Dictionary<Identity, Tag> tags = (await _tagRepository.GetManyAsync(wanted, ct)).ToDictionary(t => t.Id);
      if (tags.Count != wanted.Count)
      {
        return BundleTagsResult.Refused(BundleEditStatus.TagNotFound);
      }

      // Every change is checked before any is made, so a refusal leaves the bundle as it was.
      IReadOnlyDictionary<Identity, AccessTagRule> rules = await _accessTagRepository.GetRulesAsync(tags.Values.Where(t => t.IsAccess).Select(t => t.Id).ToList(), ct);
      AccessLevel? level = AccessDecision.LevelFor(bundle.AccessEntries, caller.Tokens);
      List<Identity> added = add.Distinct().Where(id => !bundle.TagIds.Contains(id)).ToList();
      List<Identity> removed = remove.Distinct().Where(bundle.TagIds.Contains).ToList();
      foreach ((Identity id, TagChange change) in add.Distinct().Select(id => (id, TagChange.Add)).Concat(remove.Distinct().Select(id => (id, TagChange.Remove))))
      {
        // The policy owns the rule (Write for a Tag; Manage, or Read plus delegation, for an Access tag).
        TagChangeDecision decision = TagChangePolicy.Allows(tags[id], rules.GetValueOrDefault(id), change, level, caller.Tokens);
        if (!decision.Allowed)
        {
          return BundleTagsResult.Refused(BundleEditStatus.Forbidden, decision.Reason);
        }
      }

      if (added.Any(id => tags[id].IsArchived))
      {
        return BundleTagsResult.Refused(BundleEditStatus.Invalid, ArchivedTagMessage);
      }

      if (added.Count > 0 || removed.Count > 0)
      {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _dbContext.BundleTags.AddRangeAsync(added.Select(id => BundleTag.Create(bundleId, id, now, caller.PrincipalId)), ct);
        foreach (Identity id in removed)
        {
          await _dbContext.BundleTags.Where(t => t.BundleId == bundleId && t.TagId == id).ExecuteDeleteAsync(ct);
        }

        await _dbContext.SaveChangesAsync(ct);
        bundle.SetTags(bundle.TagIds.Except(removed).Concat(added));

        // Access tags grant and take back in the same transaction (POC-5b): one access event per tag that changed rows.
        IReadOnlyList<AccessEntry> rows = bundle.AccessEntries;
        List<BundleAccessChange> accessChanges = [];
        foreach ((Identity id, TagChange change) in added.Select(id => (id, TagChange.Add)).Concat(removed.Select(id => (id, TagChange.Remove))))
        {
          if (!rules.TryGetValue(id, out AccessTagRule? rule))
          {
            continue;
          }

          AccessRowChange rowChange = change == TagChange.Add ? AccessTagRows.ForAdd(rule, rows) : AccessTagRows.ForRemove(rule, rows);
          if (rowChange.Changed)
          {
            rows = rowChange.Entries;
            accessChanges.Add(new BundleAccessChange(
              bundleId.Value,
              id.Value,
              change == TagChange.Add ? BundleAccessCause.TagAdded : BundleAccessCause.TagRemoved,
              rowChange.Added.Select(AclRowValues.From).ToList(),
              rowChange.Removed.Select(AclRowValues.From).ToList()));
          }
        }

        if (accessChanges.Count > 0)
        {
          await _aclRepository.ReplaceAsync(bundleId, rows, now, caller.PrincipalId, ct);
          bundle.SetAccess(rows);
        }

        Actor actor = await _origin.GetActorAsync(ct);
        foreach (Identity id in added)
        {
          await AddAsync(OutboxMessageTypes.BundleTagged, OutboxPayload.For(new BundleTagChanged(bundleId.Value, id.Value)), actor, now, ct);
        }

        foreach (Identity id in removed)
        {
          await AddAsync(OutboxMessageTypes.BundleUntagged, OutboxPayload.For(new BundleTagChanged(bundleId.Value, id.Value)), actor, now, ct);
        }

        foreach (BundleAccessChange accessChange in accessChanges)
        {
          await AddAsync(OutboxMessageTypes.BundleAccessChanged, OutboxPayload.For(accessChange), actor, now, ct);
        }

        await AddAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundleId), actor, now, ct);
      }

      await transaction.CommitAsync(ct);
      return new BundleTagsResult(BundleEditStatus.Ok, added, removed, null);
    }
  }

  // Locks the bundle and loads it. Not visible → not found (never forbidden); visible without Write → forbidden
  // (for tags the policy decides instead, so it can give its own reason).
  private async Task<(Bundle? Bundle, BundleEditResult? Refused)> LockForWriteAsync(Identity bundleId, AccessCaller caller, CancellationToken ct, bool checkWrite = true)
  {
    try
    {
      await _bundleRepository.LockAsync(bundleId, ct);
    }
    catch (KeyNotFoundException)
    {
      return (null, BundleEditResult.Refused(BundleEditStatus.NotFound));
    }

    Bundle? bundle = await _bundleRepository.GetByIdAsync(bundleId, ct);
    if (bundle is null)
    {
      return (null, BundleEditResult.Refused(BundleEditStatus.NotFound));
    }

    AccessLevel? level = AccessDecision.LevelFor(bundle.AccessEntries, caller.Tokens);
    if (level is null)
    {
      return (null, BundleEditResult.Refused(BundleEditStatus.NotFound));
    }

    if (checkWrite && !AccessDecision.Allows(level, AccessLevel.Write))
    {
      return (null, BundleEditResult.Refused(BundleEditStatus.Forbidden, TagChangePolicy.ReadOnlyReason));
    }

    return (bundle, null);
  }

  private async Task AddAsync(string type, string payload, Actor actor, DateTimeOffset now, CancellationToken ct) =>
    await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), type, payload, now.UtcDateTime, actor, now), ct);
}