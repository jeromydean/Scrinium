using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services;

/// <summary>
/// Promotes sheets into new bundles and moves sheets between bundles. Each operation changes one sheet
/// row, plus the bundles it creates or deletes, their ACL rows and outbox messages, in one database
/// transaction. It locks every bundle it touches, in ascending id order, before reading positions.
/// </summary>
public sealed class SheetHierarchyService : ISheetHierarchyService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IBundleRepository _bundleRepository;
  private readonly ISheetRepository _sheetRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IIngestionJobRepository _jobRepository;
  private readonly IStatusRepository _statusRepository;
  private readonly IDocumentNumberAllocator _documentNumberAllocator;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public SheetHierarchyService(
    ScriniumDbContext dbContext,
    IBundleRepository bundleRepository,
    ISheetRepository sheetRepository,
    IAclRepository aclRepository,
    IOutboxRepository outboxRepository,
    IIngestionJobRepository jobRepository,
    IStatusRepository statusRepository,
    IDocumentNumberAllocator documentNumberAllocator,
    IIdGenerator idGenerator,
    IRequestOrigin origin,
    TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(sheetRepository);
    ArgumentNullException.ThrowIfNull(aclRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(jobRepository);
    ArgumentNullException.ThrowIfNull(statusRepository);
    ArgumentNullException.ThrowIfNull(documentNumberAllocator);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);

    _dbContext = dbContext;
    _bundleRepository = bundleRepository;
    _sheetRepository = sheetRepository;
    _aclRepository = aclRepository;
    _outboxRepository = outboxRepository;
    _jobRepository = jobRepository;
    _statusRepository = statusRepository;
    _documentNumberAllocator = documentNumberAllocator;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public async Task<Identity> PromoteAsync(Identity sheetId, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(tokens);

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      Sheet sheet = await GetRequiredSheetAsync(sheetId, ct);
      Identity oldBundleId = sheet.BundleId;

      // Lock first, so the sheet count below can't change before the move commits.
      await _bundleRepository.LockAsync(oldBundleId, ct);
      await EnsureStillInAsync(sheet, oldBundleId, ct);
      Bundle oldBundle = await GetRequiredBundleAsync(oldBundleId, ct);
      EnsureAccess(oldBundle, tokens);

      if (await _sheetRepository.CountInBundleAsync(oldBundleId, ct) <= 1)
      {
        throw new InvalidOperationException($"Sheet {sheetId} is the only sheet of its bundle.");
      }

      DateTimeOffset now = _timeProvider.GetUtcNow();
      Bundle newBundle = Bundle.Create(_idGenerator.NewId(), await _documentNumberAllocator.NextAsync(ct), now, sheet.UploadedBy);
      newBundle.SetAccess(oldBundle.AccessEntries);

      // The new document keeps the old one's type and tags (POC-5), not its title: it is another document.
      // Each tag row keeps who added it and when.
      // It starts at the type's first status, with nobody assigned and no dates (WORK-1).
      newBundle.SetDocumentType(oldBundle.DocumentTypeId, StatusRules.AfterTypeChange(null, await _statusRepository.ListForTypeAsync(oldBundle.DocumentTypeId, ct)));
      List<BundleTag> tags = await _dbContext.BundleTags.AsNoTracking().Where(t => t.BundleId == oldBundleId).ToListAsync(ct);
      newBundle.SetTags(tags.Select(t => t.TagId));
      await _dbContext.BundleTags.AddRangeAsync(tags.Select(t => BundleTag.Create(newBundle.Id, t.TagId, t.AddedAt, t.AddedBy)), ct);
      await _bundleRepository.AddAsync(newBundle, ct);

      // Copy the old bundle's ACL with its levels and sources, so the promotion changes nobody's access.
      await _aclRepository.AddAsync(newBundle.Id, oldBundle.AccessEntries, now, null, ct);

      sheet.MoveTo(newBundle.Id, SheetPositions.First);
      await _sheetRepository.UpdateAsync(sheet, ct);

      oldBundle.Touch(now);
      await _bundleRepository.UpdateAsync(oldBundle, ct);

      // The old bundle lost a sheet, so each of its remaining sheets gets the new page count (UI-30).
      await AddMessageAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(newBundle.Id), now, ct);
      await AddMessageAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(oldBundleId), now, ct);
      await AddMessageAsync(OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sheet.Id, oldBundleId), now, ct);

      await transaction.CommitAsync(ct);
      return newBundle.Id;
    }
  }

  /// <inheritdoc />
  public async Task MoveToBundleAsync(Identity sheetId, Identity targetBundleId, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(targetBundleId);
    ArgumentNullException.ThrowIfNull(tokens);

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      Sheet sheet = await GetRequiredSheetAsync(sheetId, ct);
      Identity sourceBundleId = sheet.BundleId;
      if (sourceBundleId == targetBundleId)
      {
        throw new ArgumentException($"Sheet {sheetId} is already in bundle {targetBundleId}.", nameof(targetBundleId));
      }

      // Both bundles, lowest id first: two opposite moves then wait for each other instead of deadlocking.
      foreach (Identity id in new[] { sourceBundleId, targetBundleId }.OrderBy(id => id.Value))
      {
        await _bundleRepository.LockAsync(id, ct);
      }

      await EnsureStillInAsync(sheet, sourceBundleId, ct);

      Bundle source = await GetRequiredBundleAsync(sourceBundleId, ct);
      Bundle target = await GetRequiredBundleAsync(targetBundleId, ct);

      // Moving changes which ACL decides the sheet's access, so the caller needs Write on both.
      EnsureAccess(source, tokens);
      EnsureAccess(target, tokens);

      DateTimeOffset now = _timeProvider.GetUtcNow();
      sheet.MoveTo(target.Id, await _bundleRepository.GetNextPositionAsync(target.Id, ct));
      await _sheetRepository.UpdateAsync(sheet, ct);

      target.Touch(now);
      await _bundleRepository.UpdateAsync(target, ct);

      // A change to a bundle's set of sheets re-indexes the bundle, so every sheet's page count stays right (UI-30).
      await AddMessageAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(target.Id), now, ct);

      // A bundle still waiting for an upload stays, even empty: the upload's Attach stage fills it.
      if (await _sheetRepository.CountInBundleAsync(source.Id, ct) == 0 && !await _jobRepository.HasUnfinishedForBundleAsync(source.Id, ct: ct))
      {
        // An empty bundle is gone: its ACL rows go with it, and its number is never handed out again.
        await _bundleRepository.DeleteAsync(source, ct);
        await AddMessageAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(source.Id), now, ct);
      }
      else
      {
        source.Touch(now);
        await _bundleRepository.UpdateAsync(source, ct);
        await AddMessageAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(source.Id), now, ct);
      }

      await AddMessageAsync(OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sheet.Id, sourceBundleId), now, ct);
      await transaction.CommitAsync(ct);
    }
  }

  private async Task<Sheet> GetRequiredSheetAsync(Identity id, CancellationToken ct)
  {
    return await _sheetRepository.GetByIdAsync(id, ct)
      ?? throw new KeyNotFoundException($"Sheet {id} does not exist.");
  }

  // The sheet was read before the lock; another move of the same sheet may have committed in between.
  private async Task EnsureStillInAsync(Sheet sheet, Identity bundleId, CancellationToken ct)
  {
    await _dbContext.Entry(sheet).ReloadAsync(ct);
    if (sheet.BundleId != bundleId)
    {
      throw new InvalidOperationException($"Sheet {sheet.Id} was moved by someone else at the same time; try again.");
    }
  }

  private async Task<Bundle> GetRequiredBundleAsync(Identity id, CancellationToken ct)
  {
    return await _bundleRepository.GetByIdAsync(id, ct)
      ?? throw new KeyNotFoundException($"Bundle {id} does not exist.");
  }

  // Promoting and moving change a bundle's sheets: Write on it.
  private static void EnsureAccess(Bundle bundle, IEnumerable<string> tokens)
  {
    if (!AccessDecision.Allows(AccessDecision.LevelFor(bundle.AccessEntries, tokens), AccessLevel.Write))
    {
      throw new UnauthorizedAccessException($"No Write access to bundle {bundle.Id}.");
    }
  }

  private async Task AddMessageAsync(string type, string payload, DateTimeOffset at, CancellationToken ct)
  {
    Actor actor = await _origin.GetActorAsync(ct);
    await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), type, payload, at.UtcDateTime, actor, at), ct);
  }
}