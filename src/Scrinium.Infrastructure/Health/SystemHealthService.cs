using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Health;

/// <summary>
/// Builds the <see cref="HealthSnapshot"/> (ADMIN-1): the API's own checks (every registered health check, from <see cref="DependencyCheckCache"/>
/// while fresh) and every process's heartbeat with its state.
/// </summary>
public sealed class SystemHealthService : ISystemHealthService
{
  private readonly HealthCheckService _checks;
  private readonly DependencyCheckCache _cache;
  private readonly IHeartbeatRepository _heartbeats;
  private readonly TimeProvider _timeProvider;
  private readonly HealthOptions _options;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public SystemHealthService(
    HealthCheckService checks,
    DependencyCheckCache cache,
    IHeartbeatRepository heartbeats,
    TimeProvider timeProvider,
    IOptions<HealthOptions> options)
  {
    ArgumentNullException.ThrowIfNull(checks);
    ArgumentNullException.ThrowIfNull(cache);
    ArgumentNullException.ThrowIfNull(heartbeats);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    _checks = checks;
    _cache = cache;
    _heartbeats = heartbeats;
    _timeProvider = timeProvider;
    _options = options.Value;
  }

  /// <inheritdoc />
  public async Task<HealthSnapshot> GetSnapshotAsync(CancellationToken ct = default)
  {
    IReadOnlyList<CheckedDependency> apiChecks = await _cache.GetAsync(RunChecksAsync, ct);
    DateTime databaseNow = await _heartbeats.GetDatabaseNowAsync(ct);
    IReadOnlyList<ServiceHeartbeat> heartbeats = await _heartbeats.ListAsync(ct);
    List<InstanceHealth> instances = heartbeats
      .Select(h => new InstanceHealth(h, HeartbeatStates.Of(h, databaseNow, _options.HeartbeatInterval), h.ReadChecks()))
      .ToList();
    return new HealthSnapshot(_timeProvider.GetUtcNow().UtcDateTime, databaseNow, apiChecks, instances);
  }

  private async Task<IReadOnlyList<CheckedDependency>> RunChecksAsync(CancellationToken ct) =>
    HealthReportMapper.ToChecks(await _checks.CheckHealthAsync(ct), _options);
}