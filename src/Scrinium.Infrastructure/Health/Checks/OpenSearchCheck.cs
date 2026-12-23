using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>
/// Reads OpenSearch's <c>_cluster/health</c> (ADMIN-1): green is healthy, yellow degraded, red unhealthy. The
/// <see cref="HttpClient.BaseAddress"/> must point at the node, like <c>OpenSearchSearchService</c>'s.
/// </summary>
public sealed class OpenSearchCheck : IHealthCheck
{
  private readonly HttpClient _httpClient;

  /// <summary>Creates the check.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
  public OpenSearchCheck(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  /// <inheritdoc />
  public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync("_cluster/health", cancellationToken))
    {
      if (!response.IsSuccessStatusCode)
      {
        return HealthCheckResult.Unhealthy("Answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ".");
      }

      using (JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken)))
      {
        JsonElement root = doc.RootElement;
        string status = root.TryGetProperty("status", out JsonElement s) ? s.GetString() ?? "unknown" : "unknown";
        long nodes = ReadLong(root, "number_of_nodes");
        long unassigned = ReadLong(root, "unassigned_shards");
        Dictionary<string, object> data = new() { ["nodes"] = nodes, ["unassignedShards"] = unassigned };
        string description = "Cluster is " + status + " with " + Count(nodes, "node") + (unassigned > 0 ? "; " + Count(unassigned, "shard") + " unassigned." : ".");
        return status switch
        {
          "green" => HealthCheckResult.Healthy(description, data),
          "yellow" => HealthCheckResult.Degraded(description, data: data),
          _ => HealthCheckResult.Unhealthy(description, data: data),
        };
      }
    }
  }

  private static long ReadLong(JsonElement root, string name) =>
    root.TryGetProperty(name, out JsonElement value) && value.TryGetInt64(out long number) ? number : 0;

  private static string Count(long count, string noun) =>
    count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");
}