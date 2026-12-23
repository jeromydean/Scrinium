namespace Scrinium.Core.Health;

/// <summary>What a process writes in each heartbeat (ADMIN-1).</summary>
/// <param name="InstanceId">The process's id, as on the leases it takes (machine name and a unique suffix).</param>
/// <param name="Service">Which process it is.</param>
/// <param name="Host">The machine it runs on.</param>
/// <param name="Version">The build's informational version.</param>
/// <param name="StartedAt">When the process started (UTC).</param>
/// <param name="ReportedAt">When it wrote this heartbeat, by its own clock (UTC).</param>
/// <param name="MigrationId">The latest database migration this build knows, or <c>null</c>.</param>
/// <param name="Checks">The results of its own dependency checks.</param>
/// <param name="CurrentWork">What it is busy with, e.g. "2 jobs", or <c>null</c> when idle.</param>
public sealed record HeartbeatReport(
  string InstanceId,
  ServiceKind Service,
  string Host,
  string Version,
  DateTime StartedAt,
  DateTime ReportedAt,
  string? MigrationId,
  IReadOnlyList<CheckedDependency> Checks,
  string? CurrentWork);