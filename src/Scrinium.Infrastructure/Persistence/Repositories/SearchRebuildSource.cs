using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="ISearchRebuildSource"/> (ADMIN-1). On PostgreSQL the bundles are walked
/// by their uuid key with an index range scan; on SQLite (the tests) in memory in <see cref="Guid"/> order.
/// </summary>
public sealed class SearchRebuildSource : ISearchRebuildSource
{
  private const string FirstSql = """
    SELECT "Id" AS "Value" FROM "Bundles" ORDER BY "Id" LIMIT @count
    """;

  private const string AfterSql = """
    SELECT "Id" AS "Value" FROM "Bundles" WHERE "Id" > @after ORDER BY "Id" LIMIT @count
    """;

  private readonly ScriniumDbContext _dbContext;

  /// <summary>Creates the source.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="dbContext"/> is null.</exception>
  public SearchRebuildSource(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  /// <inheritdoc />
  public Task<long> CountSheetsAsync(CancellationToken ct = default) => _dbContext.Sheets.LongCountAsync(ct);

  /// <inheritdoc />
  public Task<long> CountBundlesAsync(CancellationToken ct = default) =>
    _dbContext.Bundles.LongCountAsync(b => _dbContext.Sheets.Any(s => s.BundleId == b.Id), ct);

  /// <inheritdoc />
  public async Task<IReadOnlyList<Identity>> NextBundleIdsAsync(Identity? after, int count, CancellationToken ct = default)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
    if (_dbContext.Database.IsNpgsql())
    {
      List<Guid> ids = after is null
        ? await _dbContext.Database.SqlQueryRaw<Guid>(FirstSql, new NpgsqlParameter("count", count)).ToListAsync(ct)
        : await _dbContext.Database.SqlQueryRaw<Guid>(AfterSql, new NpgsqlParameter("after", after.Value), new NpgsqlParameter("count", count)).ToListAsync(ct);
      return ids.Select(id => new Identity(id)).ToList();
    }

    List<Identity> all = await _dbContext.Bundles.AsNoTracking().Select(b => b.Id).ToListAsync(ct);
    return all
      .Where(id => after is null || id.Value.CompareTo(after.Value) > 0)
      .OrderBy(id => id.Value)
      .Take(count)
      .ToList();
  }
}