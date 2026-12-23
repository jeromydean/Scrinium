using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Core.Health;

namespace Scrinium.API.Tests;

/// <summary>A health check with a fixed answer, in place of the API's real checks; no network.</summary>
public sealed class FixedDependencyCheck(HealthStatus status) : IHealthCheck
{
  public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
    Task.FromResult(new HealthCheckResult(status, "Fixed " + status + " (test)."));

  /// <summary>Replaces every registered check with fixed ones: the readiness checks healthy unless overridden, plus the overrides.</summary>
  public static void Replace(IServiceCollection services, params (string Name, HealthStatus Status)[] overrides)
  {
    services.PostConfigure<HealthCheckServiceOptions>(options =>
    {
      options.Registrations.Clear();
      foreach (string name in DependencyCheckNames.Readiness.Concat(overrides.Select(o => o.Name)).Distinct())
      {
        HealthStatus status = overrides.Any(o => o.Name == name) ? overrides.First(o => o.Name == name).Status : HealthStatus.Healthy;
        string[] tags = DependencyCheckNames.Readiness.Contains(name) ? [DependencyCheckNames.ReadyTag] : [];
        options.Registrations.Add(new HealthCheckRegistration(name, new FixedDependencyCheck(status), HealthStatus.Unhealthy, tags));
      }
    });
  }
}