using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// Reads the database's size, its largest tables and its latest applied migration (ADMIN-1). The sizes come from
/// PostgreSQL's catalog functions; on another database (the SQLite tests) <see cref="GetSizeAsync"/> returns
/// <c>null</c>. Tested against PostgreSQL by <c>DatabaseStatsTests</c> (tests/Scrinium.Containers.Tests).
/// </summary>
public sealed class DatabaseStatsRepository : IDatabaseStatsReader
{
  private const string DatabaseSizeSql = """
    SELECT pg_database_size(current_database()) AS "Value"
    """;

  // Tables of the connection's schemas with their indexes and TOAST data.
  private const string LargestTablesSql = """
    SELECT c.relname AS "Name", pg_total_relation_size(c.oid) AS "Bytes"
    FROM pg_class AS c
    JOIN pg_namespace AS n ON n.oid = c.relnamespace
    WHERE c.relkind IN ('r', 'p')
      AND n.nspname NOT IN ('pg_catalog', 'information_schema')
      AND n.nspname NOT LIKE 'pg_toast%'
    ORDER BY pg_total_relation_size(c.oid) DESC, c.relname
    LIMIT @count
    """;

  private readonly ScriniumDbContext _dbContext;

  /// <summary>Creates the reader.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="dbContext"/> is null.</exception>
  public DatabaseStatsRepository(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  /// <inheritdoc />
  public async Task<DatabaseSize?> GetSizeAsync(CancellationToken ct = default)
  {
    if (!_dbContext.Database.IsNpgsql())
    {
      return null;
    }

    long total = (await _dbContext.Database.SqlQueryRaw<long>(DatabaseSizeSql).ToListAsync(ct)).Single();
    List<TableRow> tables = await _dbContext.Database
      .SqlQueryRaw<TableRow>(LargestTablesSql, new NpgsqlParameter("count", DatabaseSize.TablesListed))
      .ToListAsync(ct);
    return new DatabaseSize(total, tables.Select(t => new TableSize(t.Name, t.Bytes)).ToList());
  }

  /// <inheritdoc />
  public async Task<string?> GetLatestAppliedMigrationAsync(CancellationToken ct = default)
  {
    IEnumerable<string> applied = await _dbContext.Database.GetAppliedMigrationsAsync(ct);
    return applied.Max(StringComparer.Ordinal);
  }

  private sealed record TableRow(string Name, long Bytes);
}