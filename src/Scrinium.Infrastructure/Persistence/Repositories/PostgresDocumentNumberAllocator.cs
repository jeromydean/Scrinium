using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// Allocates document numbers from the PostgreSQL sequence <see cref="ScriniumDbContext.DocumentNumberSequence"/>,
/// through the context's connection and inside its current transaction. A rolled-back transaction
/// still uses up its number (sequences are not transactional), so numbers are never reused.
/// </summary>
public sealed class PostgresDocumentNumberAllocator : IDocumentNumberAllocator
{
  private const string NextValueSql = """SELECT nextval('"DocumentNumbers"') AS "Value" """;

  private readonly ScriniumDbContext _dbContext;

  /// <summary>Creates the allocator over <paramref name="dbContext"/>.</summary>
  public PostgresDocumentNumberAllocator(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  /// <inheritdoc />
  public async Task<long> NextAsync(CancellationToken ct = default)
  {
    List<long> values = await _dbContext.Database.SqlQueryRaw<long>(NextValueSql).ToListAsync(ct);
    return values.Single();
  }
}