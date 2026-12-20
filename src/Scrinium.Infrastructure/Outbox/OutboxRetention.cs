using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Keeps the outbox from growing without limit: deletes events whose deliveries are all processed
/// once they are older than <see cref="OutboxOptions.Retention"/>, in chunks so no single statement
/// holds locks for long. Events with a pending or dead delivery are kept.
/// </summary>
public sealed class OutboxRetention : IOutboxRetention
{
  /// <summary>The most events one delete statement removes.</summary>
  public const int ChunkSize = 1000;

  private readonly ScriniumDbContext _dbContext;
  private readonly TimeProvider _timeProvider;
  private readonly OutboxOptions _options;

  public OutboxRetention(ScriniumDbContext dbContext, TimeProvider timeProvider, IOptions<OutboxOptions> options)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    _dbContext = dbContext;
    _timeProvider = timeProvider;
    _options = options.Value;
  }

  /// <inheritdoc />
  public async Task<OutboxRetentionResult> RunAsync(CancellationToken ct)
  {
    DateTime cutoff = _timeProvider.GetUtcNow().UtcDateTime - _options.Retention;

    int deleted = 0;
    while (true)
    {
      // Deliveries go with their event through the cascading foreign key.
      int chunk = await _dbContext.OutboxMessages
        .Where(m => m.CreatedAt < cutoff && m.Deliveries.All(d => d.ProcessedAt != null))
        .OrderBy(m => m.CreatedAt)
        .Take(ChunkSize)
        .ExecuteDeleteAsync(ct);
      deleted += chunk;
      if (chunk < ChunkSize)
      {
        break;
      }
    }

    int deadLetters = await _dbContext.OutboxDeliveries
      .CountAsync(d => d.ProcessedAt == null && d.Attempts >= OutboxDispatcher.MaxAttempts, ct);

    return new OutboxRetentionResult(deleted, deadLetters);
  }
}