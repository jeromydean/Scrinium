using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

public sealed class OutboxRepository : IOutboxRepository
{
  private readonly ScriniumDbContext _dbContext;

  public OutboxRepository(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  public async Task AddAsync(OutboxMessage message, CancellationToken ct = default)
  {
    await _dbContext.OutboxMessages.AddAsync(message, ct);
    await _dbContext.SaveChangesAsync(ct);
  }

  public async Task<int> AddSheetIndexMessagesForAllSheetsAsync(int batchSize, CancellationToken ct = default)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

    // Ids only: a million sheets is a few dozen MB, far less than loading the sheets.
    List<Identity> sheetIds = await _dbContext.Sheets.AsNoTracking().Select(s => s.Id).ToListAsync(ct);

    foreach (Identity[] batch in sheetIds.Chunk(batchSize))
    {
      List<OutboxMessage> messages = batch
        .Select(id => new OutboxMessage(Identity.New(), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(id)))
        .ToList();
      await _dbContext.OutboxMessages.AddRangeAsync(messages, ct);
      await _dbContext.SaveChangesAsync(ct);

      // Stop tracking the saved batch so memory stays flat across batches.
      foreach (OutboxMessage message in messages)
      {
        _dbContext.Entry(message).State = EntityState.Detached;
      }
    }

    return sheetIds.Count;
  }

  public async Task<IReadOnlyList<OutboxMessage>> GetUnprocessedAsync(int batchSize, IReadOnlyCollection<string> messageTypes, int maxAttempts, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(messageTypes);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

    if (messageTypes.Count == 0)
    {
      return [];
    }

    return await _dbContext.OutboxMessages
      .Where(m => m.ProcessedAt == null && m.Attempts < maxAttempts && messageTypes.Contains(m.Type))
      .OrderBy(m => m.CreatedAt)
      .Take(batchSize)
      .ToListAsync(ct);
  }

  public async Task MarkAsProcessedAsync(Identity id, CancellationToken ct = default)
  {
    OutboxMessage? message = await _dbContext.OutboxMessages.FirstOrDefaultAsync(m => m.Id == id, ct);
    if (message != null)
    {
      message.MarkAsProcessed();
      await _dbContext.SaveChangesAsync(ct);
    }
  }

  public async Task RecordFailureAsync(Identity id, string errorMessage, CancellationToken ct = default)
  {
    OutboxMessage? message = await _dbContext.OutboxMessages.FirstOrDefaultAsync(m => m.Id == id, ct);
    if (message != null)
    {
      message.RecordFailure(errorMessage);
      await _dbContext.SaveChangesAsync(ct);
    }
  }
}