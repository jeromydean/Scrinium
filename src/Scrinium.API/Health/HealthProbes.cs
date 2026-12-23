using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Scrinium.API.Health;

/// <summary>
/// The options of <c>/health/live</c> and <c>/health/ready</c> (ADMIN-1): anonymous callers learn only
/// <c>Healthy</c> (200) or <c>Unhealthy</c> (503). A degraded check (slow, or a yellow cluster) still counts as healthy.
/// </summary>
public static class HealthProbes
{
  /// <summary>The probe options running the checks <paramref name="predicate"/> picks.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is null.</exception>
  public static HealthCheckOptions Options(Func<HealthCheckRegistration, bool> predicate)
  {
    ArgumentNullException.ThrowIfNull(predicate);
    return new HealthCheckOptions
    {
      Predicate = predicate,
      ResultStatusCodes =
      {
        [HealthStatus.Healthy] = StatusCodes.Status200OK,
        [HealthStatus.Degraded] = StatusCodes.Status200OK,
        [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
      },
      ResponseWriter = (context, report) =>
      {
        context.Response.ContentType = "text/plain";
        return context.Response.WriteAsync(StatusText(report.Status), context.RequestAborted);
      },
    };
  }

  /// <summary><c>Unhealthy</c> for an unhealthy report, otherwise <c>Healthy</c>.</summary>
  public static string StatusText(HealthStatus status) => status == HealthStatus.Unhealthy ? "Unhealthy" : "Healthy";
}