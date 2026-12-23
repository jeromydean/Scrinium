using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>
/// Checks Gotenberg's <c>GET /health</c> (ADMIN-1): <c>"status": "up"</c> is healthy. Gotenberg answers 503 with
/// <c>"down"</c> when one of its modules (e.g. LibreOffice) is broken, which is unhealthy.
/// </summary>
public sealed class GotenbergCheck : IHealthCheck
{
  private readonly HttpClient _httpClient;

  /// <summary>Creates the check; <paramref name="httpClient"/>'s base address is Gotenberg's.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
  public GotenbergCheck(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  /// <inheritdoc />
  public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync("health", cancellationToken))
    {
      string body = await response.Content.ReadAsStringAsync(cancellationToken);
      string? status = ReadStatus(body);
      if (response.IsSuccessStatusCode && status == "up")
      {
        return HealthCheckResult.Healthy("Up.");
      }

      return HealthCheckResult.Unhealthy(status is null
        ? "Answered " + (int)response.StatusCode + " " + response.ReasonPhrase + "."
        : "Reports itself " + status + ".");
    }
  }

  private static string? ReadStatus(string body)
  {
    try
    {
      using (JsonDocument doc = JsonDocument.Parse(body))
      {
        return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("status", out JsonElement s) ? s.GetString() : null;
      }
    }
    catch (JsonException)
    {
      return null;
    }
  }
}