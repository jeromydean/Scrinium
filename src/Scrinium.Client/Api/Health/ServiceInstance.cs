namespace Scrinium.Client.Api.Health;

/// <summary>One running (or silent, or stopped) process (ADMIN-1).</summary>
/// <param name="InstanceId">Its id.</param>
/// <param name="Service"><c>api</c>, <c>worker</c> or <c>processing</c>.</param>
/// <param name="Host">The machine it runs on.</param>
/// <param name="Version">Its build's version.</param>
/// <param name="StartedAt">When it started (UTC).</param>
/// <param name="LastSeenAt">When the database last heard from it (UTC).</param>
/// <param name="ReportedAt">When it wrote its last heartbeat, by its own clock (UTC).</param>
/// <param name="StoppedAt">When it stopped cleanly (UTC), or <c>null</c>.</param>
/// <param name="State"><c>live</c>, <c>silent</c> or <c>stopped</c>.</param>
/// <param name="MigrationId">The latest migration its build knows.</param>
/// <param name="CurrentWork">What it was busy with, or <c>null</c>.</param>
/// <param name="Checks">Its own dependency checks.</param>
public sealed record ServiceInstance(
  string InstanceId,
  string Service,
  string Host,
  string Version,
  DateTime StartedAt,
  DateTime LastSeenAt,
  DateTime ReportedAt,
  DateTime? StoppedAt,
  string State,
  string? MigrationId,
  string? CurrentWork,
  IReadOnlyList<DependencyCheck> Checks);