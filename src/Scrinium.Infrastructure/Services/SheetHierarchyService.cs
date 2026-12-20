using Microsoft.EntityFrameworkCore.Storage;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services;

/// <summary>
/// Promotes and demotes sheets. Each operation updates sheets, ACL rows and outbox messages in one
/// database transaction, and re-indexes only the sheets whose position or bundle changed.
/// </summary>
public sealed class SheetHierarchyService : ISheetHierarchyService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly ISheetRepository _sheetRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IDocumentNumberAllocator _documentNumberAllocator;
  private readonly IIdGenerator _idGenerator;
  private readonly TimeProvider _timeProvider;

  public SheetHierarchyService(
    ScriniumDbContext dbContext,
    ISheetRepository sheetRepository,
    IAclRepository aclRepository,
    IOutboxRepository outboxRepository,
    IDocumentNumberAllocator documentNumberAllocator,
    IIdGenerator idGenerator,
    TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(sheetRepository);
    ArgumentNullException.ThrowIfNull(aclRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(documentNumberAllocator);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(timeProvider);

    _dbContext = dbContext;
    _sheetRepository = sheetRepository;
    _aclRepository = aclRepository;
    _outboxRepository = outboxRepository;
    _documentNumberAllocator = documentNumberAllocator;
    _idGenerator = idGenerator;
    _timeProvider = timeProvider;
  }

  public async Task PromoteAsync(Identity sheetId, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(tokens);

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      Sheet sheet = await GetRequiredAsync(sheetId, ct);
      if (sheet.ParentSheetId is not Identity oldRootId)
      {
        throw new InvalidOperationException($"Sheet {sheetId} is already a root.");
      }

      Sheet oldRoot = await GetRequiredAsync(oldRootId, ct);
      EnsureAccess(oldRoot, tokens);

      int oldPosition = sheet.SequenceNumber;
      // The promoted sheet starts a new bundle, so it gets a new number.
      sheet.Promote(await _documentNumberAllocator.NextAsync(ct));
      sheet.SetAllowedAccessTokens(oldRoot.AllowedAccessTokens);
      await _sheetRepository.UpdateAsync(sheet, ct);

      // Copy the old root's ACL, so the promotion changes nobody's access.
      await _aclRepository.AddAsync(sheet.Id, oldRoot.AllowedAccessTokens, ct);
      await AddIndexMessageAsync(sheet.Id, ct);

      // Close the gap the promoted sheet left in its old bundle. The unique index on
      // (ParentSheetId, SequenceNumber) is checked per row, so shift one sheet per save, lowest
      // first: each sheet moves into the slot that was just freed and never meets a duplicate.
      IReadOnlyList<Sheet> siblings = await _sheetRepository.GetChildrenAsync(oldRoot.Id, ct);
      foreach (Sheet sibling in siblings.OrderBy(s => s.SequenceNumber))
      {
        if (sibling.SequenceNumber > oldPosition)
        {
          sibling.MoveTo(sibling.SequenceNumber - 1);
          await _sheetRepository.UpdateAsync(sibling, ct);
          await AddIndexMessageAsync(sibling.Id, ct);
        }
      }

      await transaction.CommitAsync(ct);
    }
  }

  public async Task DemoteAsync(Identity sheetId, Identity newRootId, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(newRootId);
    ArgumentNullException.ThrowIfNull(tokens);

    if (sheetId == newRootId)
    {
      throw new ArgumentException("A sheet cannot be demoted under itself.", nameof(newRootId));
    }

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      Sheet sheet = await GetRequiredAsync(sheetId, ct);
      if (!sheet.IsRoot)
      {
        throw new InvalidOperationException($"Sheet {sheetId} is not a root.");
      }

      Sheet newRoot = await GetRequiredAsync(newRootId, ct);
      if (!newRoot.IsRoot)
      {
        throw new ArgumentException($"Sheet {newRootId} is not a root.", nameof(newRootId));
      }

      // Demoting moves the sheet from one ACL to another, so the caller needs access to both.
      EnsureAccess(sheet, tokens);
      EnsureAccess(newRoot, tokens);

      if (await _sheetRepository.HasChildrenAsync(sheet.Id, ct))
      {
        throw new InvalidOperationException($"Sheet {sheetId} has children; move or promote them first.");
      }

      int position = await _sheetRepository.GetNextSequenceNumberAsync(newRoot.Id, ct);
      sheet.Demote(newRoot, position);
      await _sheetRepository.UpdateAsync(sheet, ct);

      // Children have no ACL rows: from now on the new root decides access.
      await _aclRepository.RemoveAllAsync(sheet.Id, ct);
      await AddIndexMessageAsync(sheet.Id, ct);

      await transaction.CommitAsync(ct);
    }
  }

  private async Task<Sheet> GetRequiredAsync(Identity id, CancellationToken ct)
  {
    return await _sheetRepository.GetByIdAsync(id, ct)
      ?? throw new KeyNotFoundException($"Sheet {id} does not exist.");
  }

  private static void EnsureAccess(Sheet root, IEnumerable<string> tokens)
  {
    if (!AccessTokens.Grants(root.AllowedAccessTokens, tokens))
    {
      throw new UnauthorizedAccessException($"No access to bundle {root.Id}.");
    }
  }

  private async Task AddIndexMessageAsync(Identity sheetId, CancellationToken ct)
  {
    await _outboxRepository.AddAsync(
      new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(sheetId), _timeProvider.GetUtcNow().UtcDateTime), ct);
  }
}