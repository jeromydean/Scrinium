using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Scrinium.Client.Authentication;

/// <summary>
/// Renews and revokes tokens at the OpenID Connect provider named by
/// <see cref="ScriniumClientOptions.Authority"/>. The endpoints come from the provider's discovery
/// document, read once. <c>Avalonia.Controls.WebView</c>, which does the sign-in, has no public
/// refresh call, so this is the client's only hand-written protocol code.
/// </summary>
public sealed partial class OidcTokenClient : ITokenClient
{
  /// <summary>The named <see cref="HttpClient"/> for the identity provider (no bearer token).</summary>
  public const string HttpClientName = "oidc";

  private const string DiscoveryPath = ".well-known/openid-configuration";

  private readonly IHttpClientFactory _httpClientFactory;
  private readonly ScriniumClientOptions _options;
  private readonly ILogger<OidcTokenClient> _logger;

  // Two callers may both read the document the first time; either result is the same.
  private volatile Endpoints? _endpoints;

  public OidcTokenClient(IHttpClientFactory httpClientFactory, IOptions<ScriniumClientOptions> options, ILogger<OidcTokenClient> logger)
  {
    ArgumentNullException.ThrowIfNull(httpClientFactory);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _httpClientFactory = httpClientFactory;
    _options = options.Value;
    _logger = logger;
  }

  public async Task<TokenRefreshResult> RefreshAsync(string refreshToken, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

    try
    {
      Endpoints endpoints = await GetEndpointsAsync(ct);
      using (FormUrlEncodedContent form = new(
      [
        new("grant_type", "refresh_token"),
        new("client_id", _options.ClientId),
        new("refresh_token", refreshToken),
      ]))
      using (HttpResponseMessage response = await CreateClient().PostAsync(endpoints.TokenEndpoint, form, ct))
      {
        if (response.IsSuccessStatusCode)
        {
          TokenResponse? tokens = await response.Content.ReadFromJsonAsync<TokenResponse>(ct);
          if (tokens?.AccessToken is not { Length: > 0 } accessToken)
          {
            return Unavailable("the token response has no access token");
          }

          TimeSpan? expiresIn = tokens.ExpiresIn is { } seconds ? TimeSpan.FromSeconds(seconds) : null;
          return TokenRefreshResult.Renewed(new SignInResult(accessToken, expiresIn, tokens.IdToken, tokens.RefreshToken));
        }

        // RFC 6749 §5.2: a refused grant is a 400 (or 401) with an "error" code, e.g. invalid_grant.
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized
          && await ReadErrorCodeAsync(response, ct) is { } error)
        {
          LogSessionEnded(_logger, error);
          return TokenRefreshResult.SessionEnded(error);
        }

        return Unavailable(DescribeStatus(response.StatusCode));
      }
    }
    catch (Exception ex) when (DescribeFailure(ex, ct) is { } reason)
    {
      return Unavailable(reason);
    }
  }

  public async Task<bool> RevokeAsync(string refreshToken, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

    try
    {
      Endpoints endpoints = await GetEndpointsAsync(ct);
      if (endpoints.RevocationEndpoint is not { } revocationEndpoint)
      {
        LogRevokeFailed(_logger, "the discovery document has no revocation_endpoint");
        return false;
      }

      using (FormUrlEncodedContent form = new(
      [
        new("token", refreshToken),
        new("token_type_hint", "refresh_token"),
        new("client_id", _options.ClientId),
      ]))
      using (HttpResponseMessage response = await CreateClient().PostAsync(revocationEndpoint, form, ct))
      {
        if (response.IsSuccessStatusCode)
        {
          return true;
        }

        LogRevokeFailed(_logger, DescribeStatus(response.StatusCode));
        return false;
      }
    }
    catch (Exception ex) when (DescribeFailure(ex, ct) is { } reason)
    {
      LogRevokeFailed(_logger, reason);
      return false;
    }
  }

  /// <summary>
  /// <c>true</c> for an address the client may send tokens to: <c>https</c>, or <c>http</c> on a
  /// loopback host only (the dev Keycloak), as the sign-in package requires.
  /// </summary>
  /// <param name="address">The address to check.</param>
  public static bool IsAllowedAddress(Uri address)
  {
    ArgumentNullException.ThrowIfNull(address);
    return address.IsAbsoluteUri
      && (address.Scheme == Uri.UriSchemeHttps || (address.Scheme == Uri.UriSchemeHttp && address.IsLoopback));
  }

  private HttpClient CreateClient() => _httpClientFactory.CreateClient(HttpClientName);

  private TokenRefreshResult Unavailable(string reason)
  {
    LogRefreshUnavailable(_logger, reason);
    return TokenRefreshResult.Unavailable(reason);
  }

  private async Task<Endpoints> GetEndpointsAsync(CancellationToken ct)
  {
    if (_endpoints is { } cached)
    {
      return cached;
    }

    Uri authority = _options.Authority;
    if (!IsAllowedAddress(authority))
    {
      throw new InvalidOperationException($"the authority {authority} must use https (http only on loopback)");
    }

    Uri discoveryUri = new(BaseAddress.Create(authority.ToString()), DiscoveryPath);
    DiscoveryDocument document = await CreateClient().GetFromJsonAsync<DiscoveryDocument>(discoveryUri, ct)
      ?? throw new InvalidOperationException("the discovery document is empty");

    // The same check the sign-in package makes: the document must describe the issuer we asked for.
    if (!string.Equals(document.Issuer?.TrimEnd('/'), authority.ToString().TrimEnd('/'), StringComparison.Ordinal))
    {
      throw new InvalidOperationException($"the discovery document names the issuer '{document.Issuer}', not {authority}");
    }

    Endpoints endpoints = new(
      ParseEndpoint(document.TokenEndpoint, "token_endpoint")
        ?? throw new InvalidOperationException("the discovery document has no token_endpoint"),
      ParseEndpoint(document.RevocationEndpoint, "revocation_endpoint"));
    _endpoints = endpoints;
    return endpoints;
  }

  private static Uri? ParseEndpoint(string? value, string name)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return null;
    }

    if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? endpoint) || !IsAllowedAddress(endpoint))
    {
      throw new InvalidOperationException($"the discovery document's {name} must be an https address (http only on loopback)");
    }

    return endpoint;
  }

  private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response, CancellationToken ct)
  {
    try
    {
      ErrorResponse? body = await response.Content.ReadFromJsonAsync<ErrorResponse>(ct);
      return string.IsNullOrWhiteSpace(body?.Error) ? null : body.Error;
    }
    catch (JsonException)
    {
      return null;
    }
  }

  private static string DescribeStatus(HttpStatusCode status) => $"HTTP {(int)status}";

  // Failures that mean "couldn't ask the provider". A cancellation by the caller is not one of them.
  private static string? DescribeFailure(Exception exception, CancellationToken ct) => exception switch
  {
    HttpRequestException { StatusCode: { } status } => DescribeStatus(status),
    HttpRequestException => "the identity provider can't be reached",
    TaskCanceledException when !ct.IsCancellationRequested => "the request timed out",
    JsonException => "the response isn't valid JSON",
    InvalidOperationException => exception.Message,
    _ => null,
  };

  [LoggerMessage(Level = LogLevel.Warning, Message = "The access token can't be renewed now: {Reason}")]
  private static partial void LogRefreshUnavailable(ILogger logger, string reason);

  [LoggerMessage(Level = LogLevel.Information, Message = "The identity provider refused the refresh token ({Error}); the session has ended")]
  private static partial void LogSessionEnded(ILogger logger, string error);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The refresh token couldn't be revoked: {Reason}")]
  private static partial void LogRevokeFailed(ILogger logger, string reason);

  private sealed record Endpoints(Uri TokenEndpoint, Uri? RevocationEndpoint);

  private sealed record DiscoveryDocument(
    [property: JsonPropertyName("issuer")] string? Issuer,
    [property: JsonPropertyName("token_endpoint")] string? TokenEndpoint,
    [property: JsonPropertyName("revocation_endpoint")] string? RevocationEndpoint);

  private sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("expires_in")] long? ExpiresIn,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken,
    [property: JsonPropertyName("id_token")] string? IdToken);

  private sealed record ErrorResponse([property: JsonPropertyName("error")] string? Error);
}