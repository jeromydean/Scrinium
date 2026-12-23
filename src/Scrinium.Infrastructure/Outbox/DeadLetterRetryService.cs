using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Scrinium.Core.Constants;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Retries dead outbox deliveries for an admin (ADMIN-1): picks the selected ones among the dead, makes them
/// claimable now, and writes <see cref="OutboxMessageTypes.OutboxDeliveriesRetried"/> with the caller as its actor,
/// in one transaction. Nothing is deleted or discarded.
/// </summary>
public sealed class DeadLetterRetryService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IOutboxAdminRepository _outbox;
  private readonly IAdminEventWriter _events;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public DeadLetterRetryService(ScriniumDbContext dbContext, IOutboxAdminRepository outbox, IAdminEventWriter events)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(outbox);
    ArgumentNullException.ThrowIfNull(events);
    _dbContext = dbContext;
    _outbox = outbox;
    _events = events;
  }

  /// <summary>Retries the dead deliveries <paramref name="selection"/> takes.</summary>
  /// <returns>How many were made claimable again.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="selection"/> is null.</exception>
  public async Task<int> RetryAsync(DeadLetterSelection selection, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(selection);
    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      IReadOnlyList<DeadLetterKey> picked = selection.Pick(await _outbox.ListDeadLettersAsync(ct));
      int retried = picked.Count == 0 ? 0 : await _outbox.RetryDeadLettersAsync(picked, ct);
      await _events.WriteAsync(
        OutboxMessageTypes.OutboxDeliveriesRetried,
        OutboxPayload.For(new DeadLettersRetried(retried, selection.ChosenBy, selection.Group)),
        ct);
      await transaction.CommitAsync(ct);
      return retried;
    }
  }
}