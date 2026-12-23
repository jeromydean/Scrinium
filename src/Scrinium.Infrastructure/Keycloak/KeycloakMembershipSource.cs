using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Security;

namespace Scrinium.Infrastructure.Keycloak;

/// <summary>
/// Reads a user's groups from Keycloak's admin API (<c>GET /admin/realms/{realm}/users/{id}/groups</c>),
/// signed in as a client-credentials client with only <c>view-users</c>. Answers are cached for 60 s per
/// user (<see cref="KeycloakMembershipCache"/>). Any failure is a <see cref="MembershipUnavailableException"/>,
/// so the caller is refused instead of being judged on stale groups.
/// </summary>
public sealed partial class KeycloakMembershipSource : IKeycloakMembershipSource
{
  /// <summary>Groups read per admin API page.</summary>
  public const int PageSize = 100;

  // A token is reused until this long before Keycloak says it expires.
  private static readonly TimeSpan TokenSafetyMargin = TimeSpan.FromSeconds(30);

  private readonly HttpClient _httpClient;
  private readonly KeycloakMembershipCache _cache;
  private readonly ILogger<KeycloakMembershipSource> _logger;

  /// <summary>Creates the source.</summary>
  public KeycloakMembershipSource(HttpClient httpClient, KeycloakMembershipCache cache, ILogger<KeycloakMembershipSource> logger)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentNullException.ThrowIfNull(cache);
    ArgumentNullException.ThrowIfNull(logger);
    _httpClient = httpClient;
    _cache = cache;
    _logger = logger;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<ExternalGroup>> GetGroupsAsync(KeycloakRealm realm, string userId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(realm);
    ArgumentException.ThrowIfNullOrWhiteSpace(userId);

    IReadOnlyList<ExternalGroup>? cached = _cache.FindGroups(realm.Issuer, userId);
    if (cached is not null)
    {
      return cached;
    }

    try
    {
      List<ExternalGroup> groups = [];
      for (int first = 0; ; first += PageSize)
      {
        IReadOnlyList<KeycloakGroup> page = await GetPageAsync(realm, userId, first, ct);
        groups.AddRange(page.Where(g => !string.IsNullOrWhiteSpace(g.Id)).Select(g => new ExternalGroup(g.Id!, g.Name)));
        if (page.Count < PageSize)
        {
          break;
        }
      }

      _cache.SetGroups(realm.Issuer, userId, groups);
      return groups;
    }
    catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
    {
      LogMembershipUnavailable(_logger, ex, realm.Issuer);
      throw new MembershipUnavailableException("Keycloak could not be asked for the user's groups.", ex);
    }
  }

  private async Task<IReadOnlyList<KeycloakGroup>> GetPageAsync(KeycloakRealm realm, string userId, int first, CancellationToken ct)
  {
    // A token Keycloak no longer accepts (restart, rotated key) is replaced once.
    for (int attempt = 0; ; attempt++)
    {
      string token = await GetTokenAsync(realm, ct);
      using (HttpRequestMessage request = new(HttpMethod.Get, realm.UserGroupsEndpoint(userId, first, PageSize)))
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using (HttpResponseMessage response = await _httpClient.SendAsync(request, ct))
        {
          if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
          {
            _cache.ForgetToken(realm.Issuer, realm.ClientId);
            continue;
          }

          if (response.StatusCode == HttpStatusCode.NotFound)
          {
            // A user Keycloak doesn't know has no groups (their token is still checked by its signature).
            return [];
          }

          response.EnsureSuccessStatusCode();
          string json = await response.Content.ReadAsStringAsync(ct);
          return JsonSerializer.Deserialize<List<KeycloakGroup>>(json) ?? [];
        }
      }
    }
  }

  private async Task<string> GetTokenAsync(KeycloakRealm realm, CancellationToken ct)
  {
    string? cached = _cache.FindToken(realm.Issuer, realm.ClientId);
    if (cached is not null)
    {
      return cached;
    }

    using (FormUrlEncodedContent form = new(
      [
        new KeyValuePair<string, string>("grant_type", "client_credentials"),
        new KeyValuePair<string, string>("client_id", realm.ClientId),
        new KeyValuePair<string, string>("client_secret", realm.ClientSecret),
      ]))
    using (HttpResponseMessage response = await _httpClient.PostAsync(realm.TokenEndpoint, form, ct))
    {
      response.EnsureSuccessStatusCode();
      TokenResponse answer = JsonSerializer.Deserialize<TokenResponse>(await response.Content.ReadAsStringAsync(ct))
        ?? throw new InvalidOperationException("Keycloak's token answer was empty.");
      if (string.IsNullOrEmpty(answer.AccessToken))
      {
        throw new InvalidOperationException("Keycloak's token answer had no access token.");
      }

      TimeSpan lifetime = TimeSpan.FromSeconds(Math.Max(0, answer.ExpiresIn)) - TokenSafetyMargin;
      if (lifetime > TimeSpan.Zero)
      {
        _cache.SetToken(realm.Issuer, realm.ClientId, answer.AccessToken, lifetime);
      }

      return answer.AccessToken;
    }
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak at {Issuer} could not be asked for a user's groups; the request is refused")]
  private static partial void LogMembershipUnavailable(ILogger logger, Exception exception, string issuer);

  private sealed record KeycloakGroup(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("name")] string? Name);

  private sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);
}