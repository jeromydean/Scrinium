using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>
/// Checks one OIDC identity provider (ADMIN-1): its discovery document answers and names a JWKS that holds signing
/// keys. Without them no new token can be validated, so nobody can sign in.
/// </summary>
public sealed class IdentityProviderCheck : IHealthCheck
{
  private readonly HttpClient _httpClient;
  private readonly Uri _discovery;

  /// <summary>Creates the check of the provider with issuer <paramref name="issuer"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
  /// <exception cref="ArgumentException">The issuer is blank or isn't an absolute URL.</exception>
  public IdentityProviderCheck(HttpClient httpClient, string issuer)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
    _httpClient = httpClient;
    _discovery = DiscoveryUrl(issuer);
  }

  /// <summary>The discovery document's URL of <paramref name="issuer"/>: <c>{issuer}/.well-known/openid-configuration</c>.</summary>
  /// <exception cref="ArgumentException"><paramref name="issuer"/> isn't an absolute URL.</exception>
  public static Uri DiscoveryUrl(string issuer)
  {
    if (!Uri.TryCreate(issuer.EndsWith('/') ? issuer : issuer + "/", UriKind.Absolute, out Uri? baseUri))
    {
      throw new ArgumentException("The issuer must be an absolute URL.", nameof(issuer));
    }

    return new Uri(baseUri, ".well-known/openid-configuration");
  }

  /// <inheritdoc />
  public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
  {
    string? jwksUri;
    using (HttpResponseMessage response = await _httpClient.GetAsync(_discovery, cancellationToken))
    {
      if (!response.IsSuccessStatusCode)
      {
        return HealthCheckResult.Unhealthy("The discovery document answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ".");
      }

      using (JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken)))
      {
        jwksUri = doc.RootElement.TryGetProperty("jwks_uri", out JsonElement value) ? value.GetString() : null;
      }
    }

    if (!Uri.TryCreate(jwksUri, UriKind.Absolute, out Uri? jwks))
    {
      return HealthCheckResult.Unhealthy("The discovery document names no signing keys (jwks_uri).");
    }

    using (HttpResponseMessage response = await _httpClient.GetAsync(jwks, cancellationToken))
    {
      if (!response.IsSuccessStatusCode)
      {
        return HealthCheckResult.Unhealthy("The signing keys answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ".");
      }

      using (JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken)))
      {
        int keys = doc.RootElement.TryGetProperty("keys", out JsonElement array) && array.ValueKind == JsonValueKind.Array ? array.GetArrayLength() : 0;
        Dictionary<string, object> data = new() { ["keys"] = keys };
        return keys == 0
          ? HealthCheckResult.Unhealthy("The provider publishes no signing keys.", data: data)
          : HealthCheckResult.Healthy("Discovery document and signing keys answer.", data);
      }
    }
  }
}