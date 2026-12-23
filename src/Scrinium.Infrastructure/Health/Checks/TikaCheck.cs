using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>Checks that Tika answers <c>GET /version</c> (ADMIN-1); the description is its version.</summary>
public sealed class TikaCheck : IHealthCheck
{
  private readonly HttpClient _httpClient;

  /// <summary>Creates the check; <paramref name="httpClient"/>'s base address is Tika's.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
  public TikaCheck(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  /// <inheritdoc />
  public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync("version", cancellationToken))
    {
      if (!response.IsSuccessStatusCode)
      {
        return HealthCheckResult.Unhealthy("Answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ".");
      }

      string version = (await response.Content.ReadAsStringAsync(cancellationToken)).Trim();
      return HealthCheckResult.Healthy(version.Length == 0 ? "Answers." : version + ".");
    }
  }
}