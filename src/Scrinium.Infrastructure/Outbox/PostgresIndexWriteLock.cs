using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Holds PostgreSQL transaction-level advisory locks on a batch's entities. It opens a transaction on the
/// scope's <see cref="ScriniumDbContext"/>, so the consumer's reads through the same context happen after
/// the locks are taken; disposing the handle ends the transaction, which releases every lock.
/// </summary>
public sealed class PostgresIndexWriteLock : IIndexWriteLock
{
  private const string LockSql = """
    SELECT pg_advisory_xact_lock(@key)
    """;

  private readonly ScriniumDbContext _dbContext;

  /// <summary>Creates the lock.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="dbContext"/> is null.</exception>
  public PostgresIndexWriteLock(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  /// <inheritdoc />
  public async Task<IAsyncDisposable> AcquireAsync(IReadOnlyCollection<Identity> keys, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(keys);

    IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct);
    try
    {
      // One key at a time, in ascending order: two holders with overlapping keys can't deadlock.
      foreach (long key in IndexWriteLockKeys.InLockOrder(keys))
      {
        await _dbContext.Database.ExecuteSqlRawAsync(LockSql, [new NpgsqlParameter("key", key)], ct);
      }
    }
    catch
    {
      await transaction.DisposeAsync();
      throw;
    }

    return new Handle(transaction);
  }

  private sealed class Handle : IAsyncDisposable
  {
    private readonly IDbContextTransaction _transaction;

    public Handle(IDbContextTransaction transaction)
    {
      _transaction = transaction;
    }

    // The holder only read; ending the transaction without a commit releases the locks.
    public async ValueTask DisposeAsync() => await _transaction.DisposeAsync();
  }
}