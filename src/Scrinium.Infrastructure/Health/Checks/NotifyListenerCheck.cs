using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>
/// Checks that the Worker's <c>LISTEN</c> connection is open (ADMIN-1). Without it new events still reach the
/// index, but only at the next poll, so this is degraded, not unhealthy.
/// </summary>
public sealed class NotifyListenerCheck : IHealthCheck
{
  private readonly PostgresNotifySignal _signal;

  /// <summary>Creates the check.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="signal"/> is null.</exception>
  public NotifyListenerCheck(PostgresNotifySignal signal)
  {
    ArgumentNullException.ThrowIfNull(signal);
    _signal = signal;
  }

  /// <inheritdoc />
  public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
    Task.FromResult(_signal.IsListening
      ? HealthCheckResult.Healthy("Listening on " + _signal.Channel.Name + ".")
      : HealthCheckResult.Degraded("Not listening on " + _signal.Channel.Name + "; new changes wait for the next poll."));
}