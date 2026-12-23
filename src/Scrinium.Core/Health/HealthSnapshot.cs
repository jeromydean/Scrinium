namespace Scrinium.Core.Health;

/// <summary>Everything the health page knows at one moment (ADMIN-1).</summary>
/// <param name="CheckedAt">When the snapshot was taken (UTC, the API's clock).</param>
/// <param name="DatabaseNow">The database's time then (UTC), the clock heartbeats are seen by.</param>
/// <param name="ApiChecks">The API's own dependency checks, run live (or from the last 10 s).</param>
/// <param name="Instances">Every process's last heartbeat.</param>
public sealed record HealthSnapshot(
  DateTime CheckedAt,
  DateTime DatabaseNow,
  IReadOnlyList<CheckedDependency> ApiChecks,
  IReadOnlyList<InstanceHealth> Instances);