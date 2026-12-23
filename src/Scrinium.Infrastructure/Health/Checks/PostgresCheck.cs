using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>Checks that PostgreSQL answers <c>SELECT 1</c>, and names its latest applied migration (ADMIN-1).</summary>
public sealed class PostgresCheck : IHealthCheck
{
  private readonly ScriniumDbContext _dbContext;

  /// <summary>Creates the check.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="dbContext"/> is null.</exception>
  public PostgresCheck(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  /// <inheritdoc />
  public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
  {
    await _dbContext.Database.SqlQueryRaw<int>("""SELECT 1 AS "Value" """).ToListAsync(cancellationToken);
    string? latest = (await _dbContext.Database.GetAppliedMigrationsAsync(cancellationToken)).LastOrDefault();
    return HealthCheckResult.Healthy(latest is null ? "Answers; no migration applied yet." : "Answers; latest migration " + latest + ".");
  }
}