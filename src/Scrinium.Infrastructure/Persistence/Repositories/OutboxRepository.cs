using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

public class OutboxRepository : IOutboxRepository
{
  private readonly ScriniumDbContext _dbContext;

  public OutboxRepository(ScriniumDbContext dbContext)
  {
    _dbContext = dbContext;
  }

  public async Task AddAsync(OutboxMessage message, CancellationToken ct = default)
  {
    await _dbContext.OutboxMessages.AddAsync(message, ct);
    await _dbContext.SaveChangesAsync(ct);
  }

  public async Task<IEnumerable<OutboxMessage>> GetUnprocessedAsync(int batchSize, CancellationToken ct = default)
  {
    return await _dbContext.OutboxMessages
      .Where(m => m.ProcessedAt == null)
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
}