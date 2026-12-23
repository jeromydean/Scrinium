using Scrinium.Core.Health;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// The one place the system's health is read from (ADMIN-1): the admin health page, its status bar badge and,
/// later, OPS-3's endpoints.
/// </summary>
public interface ISystemHealthService
{
  /// <summary>
  /// Takes a snapshot: the API's own checks, every process's heartbeat, the outbox, the processing queue, the search
  /// index and cluster, and the database.
  /// </summary>
  Task<HealthSnapshot> GetSnapshotAsync(CancellationToken ct = default);

  /// <summary>The problems in <paramref name="snapshot"/>, worst first, by the configured thresholds and the current time.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is null.</exception>
  IReadOnlyList<HealthProblem> ProblemsOf(HealthSnapshot snapshot);
}