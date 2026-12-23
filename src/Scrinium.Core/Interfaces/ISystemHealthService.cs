using Scrinium.Core.Health;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// The one place the system's health is read from (ADMIN-1): the admin health page, its status bar badge and,
/// later, OPS-3's endpoints.
/// </summary>
public interface ISystemHealthService
{
  /// <summary>Takes a snapshot: the API's own checks and every process's heartbeat.</summary>
  Task<HealthSnapshot> GetSnapshotAsync(CancellationToken ct = default);
}