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

  private readonly ScriniumDbContext _dbContext;
  private readonly IBundleRepository _bundleRepository;
  private readonly ITagRepository _tagRepository;
  private readonly IDocumentTypeRepository _documentTypeRepository;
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
    IDocumentTypeRepository documentTypeRepository,
    IOutboxRepository outboxRepository,
    IIdGenerator idGenerator,
    IRequestOrigin origin,
    TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(tagRepository);
    ArgumentNullException.ThrowIfNull(documentTypeRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _bundleRepository = bundleRepository;
    _tagRepository = tagRepository;
    _documentTypeRepository = documentTypeRepository;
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
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(caller);
    ArgumentNullException.ThrowIfNull(tagId);

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      (Bundle? bundle, BundleEditResult? refused) = await LockForWriteAsync(bundleId, caller, ct, checkWrite: false);
      if (bundle is null)
      {
        return refused ?? BundleEditResult.Refused(BundleEditStatus.NotFound);
      }

      Tag? tag = await _tagRepository.GetAsync(tagId, ct);
      if (tag is null)
      {
        return BundleEditResult.Refused(BundleEditStatus.TagNotFound);
      }

      // The policy owns the rule (Write in POC-5; per-tag delegation in POC-5b).
      TagChangeDecision decision = TagChangePolicy.Allows(tag, change, AccessDecision.LevelFor(bundle.AccessEntries, caller.Tokens), caller.Tokens);
      if (!decision.Allowed)
      {
        return BundleEditResult.Refused(BundleEditStatus.Forbidden, decision.Reason);
      }

      bool present = bundle.TagIds.Contains(tagId);
      if (change == TagChange.Add && tag.IsArchived && !present)
      {
        return BundleEditResult.Refused(BundleEditStatus.Invalid, ArchivedTagMessage);
      }

      bool changed = change == TagChange.Add ? !present : present;
      if (changed)
      {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (change == TagChange.Add)
        {
          await _dbContext.BundleTags.AddAsync(BundleTag.Create(bundleId, tagId, now, caller.PrincipalId), ct);
          bundle.SetTags(bundle.TagIds.Append(tagId));
        }
        else
        {
          await _dbContext.BundleTags.Where(t => t.BundleId == bundleId && t.TagId == tagId).ExecuteDeleteAsync(ct);
          bundle.SetTags(bundle.TagIds.Where(id => id != tagId));
        }

        Actor actor = await _origin.GetActorAsync(ct);
        string type = change == TagChange.Add ? OutboxMessageTypes.BundleTagged : OutboxMessageTypes.BundleUntagged;
        await AddAsync(type, OutboxPayload.For(new BundleTagChanged(bundleId.Value, tagId.Value)), actor, now, ct);
        await AddAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundleId), actor, now, ct);
      }

      await transaction.CommitAsync(ct);
      return new BundleEditResult(BundleEditStatus.Ok, BundleProperties.Of(bundle), [], changed, null);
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