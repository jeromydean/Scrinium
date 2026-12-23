using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>One process in <c>GET /api/admin/health</c> (ADMIN-1), from its last heartbeat.</summary>
/// <param name="InstanceId">Its id, as on the leases it takes.</param>
/// <param name="Service"><c>api</c>, <c>worker</c> or <c>processing</c>.</param>
/// <param name="Host">The machine it runs on.</param>
/// <param name="Version">Its build's version.</param>
/// <param name="StartedAt">When it started (UTC).</param>
/// <param name="LastSeenAt">When the database last heard from it (UTC, the database's clock).</param>
/// <param name="ReportedAt">When it wrote its last heartbeat (UTC, its own clock).</param>
/// <param name="StoppedAt">When it stopped cleanly (UTC), or <c>null</c>.</param>
/// <param name="State"><c>live</c>, <c>silent</c> or <c>stopped</c>.</param>
/// <param name="MigrationId">The latest migration its build knows.</param>
/// <param name="CurrentWork">What it was busy with, or <c>null</c>.</param>
/// <param name="Checks">Its own dependency checks.</param>
public sealed record InstanceResponse(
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
  IReadOnlyList<DependencyCheckResponse> Checks)
{
  /// <summary>Maps an instance.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
  public static InstanceResponse From(InstanceHealth instance)
  {
    ArgumentNullException.ThrowIfNull(instance);
    ServiceHeartbeat h = instance.Heartbeat;
    return new InstanceResponse(
      h.InstanceId,
      HealthNames.Of(h.Service),
      h.Host,
      h.Version,
      h.StartedAt,
      h.LastSeenAt,
      h.ReportedAt,
      h.StoppedAt,
      HealthNames.Of(instance.State),
      h.MigrationId,
      h.CurrentWork,
      instance.Checks.Select(DependencyCheckResponse.From).ToList());
  }
}