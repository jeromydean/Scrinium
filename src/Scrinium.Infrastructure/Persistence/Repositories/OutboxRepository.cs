using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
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