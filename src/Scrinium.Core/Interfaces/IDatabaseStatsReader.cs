using Scrinium.Core.Health;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads the database's size and migration state (ADMIN-1).</summary>
public interface IDatabaseStatsReader
{
  /// <summary>The database's size and its largest tables, or <c>null</c> when the database can't tell (not PostgreSQL).</summary>
  Task<DatabaseSize?> GetSizeAsync(CancellationToken ct = default);

  /// <summary>The latest migration applied to the database, or <c>null</c> when none is recorded.</summary>
  Task<string?> GetLatestAppliedMigrationAsync(CancellationToken ct = default);
}