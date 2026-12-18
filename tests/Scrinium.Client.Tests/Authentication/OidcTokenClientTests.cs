using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Client.Authentication;

namespace Scrinium.Client.Tests.Authentication;

public sealed class OidcTokenClientTests : IDisposable
{
  private const string Authority = "http://localhost:8180/realms/scrinium";
  private const string TokenEndpoint = Authority + "/protocol/openid-connect/token";
  private const string RevocationEndpoint = Authority + "/protocol/openid-connect/revoke";

  private readonly ScriptedHttpMessageHandler _handler = new();

  public void Dispose() => _handler.Dispose();

  [Fact]
  public async Task RefreshAsync_TokenEndpointAnswers_PostsTheGrantAndReturnsTheNewTokens()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery())
      .Respond(HttpStatusCode.OK, Json(new Dictionary<string, object>
      {
        ["access_token"] = "access-2",
        ["expires_in"] = 3600,
        ["refresh_token"] = "refresh-2",
        ["id_token"] = "id-2",
      }));

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshResult.Renewed(new SignInResult("access-2", TimeSpan.FromHours(1), "id-2", "refresh-2")), result);
    Assert.Collection(
      _handler.Requests,
      discovery =>
      {
        Assert.Equal(HttpMethod.Get, discovery.Method);
        Assert.Equal(new Uri(Authority + "/.well-known/openid-configuration"), discovery.Uri);
      },
      token =>
      {
        Assert.Equal(HttpMethod.Post, token.Method);
        Assert.Equal(new Uri(TokenEndpoint), token.Uri);
        Assert.Equal("grant_type=refresh_token&client_id=scrinium-desktop&refresh_token=refresh-1", token.Body);
      });
  }

  [Fact]
  public async Task RefreshAsync_NoRotatedTokenOrExpiry_ReturnsThemAsNull()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery())
      .Respond(HttpStatusCode.OK, Json(new Dictionary<string, object> { ["access_token"] = "access-2" }));

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshResult.Renewed(new SignInResult("access-2", null, null, null)), result);
  }

  [Fact]
  public async Task RefreshAsync_TwoRefreshes_ReadsTheDiscoveryDocumentOnce()
  {
    string tokens = Json(new Dictionary<string, object> { ["access_token"] = "access-2" });
    _handler.Respond(HttpStatusCode.OK, Discovery()).Respond(HttpStatusCode.OK, tokens).Respond(HttpStatusCode.OK, tokens);
    OidcTokenClient client = CreateClient();

    await client.RefreshAsync("refresh-1", TestContext.Current.CancellationToken);
    await client.RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Single(_handler.Requests, r => r.Method == HttpMethod.Get);
    Assert.Equal(2, _handler.Requests.Count(r => r.Method == HttpMethod.Post));
  }

  [Theory]
  [InlineData(HttpStatusCode.BadRequest)]
  [InlineData(HttpStatusCode.Unauthorized)]
  public async Task RefreshAsync_GrantRefused_ReturnsSessionEnded(HttpStatusCode status)
  {
    _handler.Respond(HttpStatusCode.OK, Discovery())
      .Respond(status, Json(new Dictionary<string, object> { ["error"] = "invalid_grant", ["error_description"] = "Session not active" }));

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshResult.SessionEnded("invalid_grant"), result);
  }

  [Fact]
  public async Task RefreshAsync_BadRequestWithoutErrorCode_ReturnsUnavailable()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery()).Respond(HttpStatusCode.BadRequest, "not json");

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshOutcome.Unavailable, result.Outcome);
  }

  [Fact]
  public async Task RefreshAsync_ServerError_ReturnsUnavailable()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery()).Respond(HttpStatusCode.ServiceUnavailable, "{}");

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshResult.Unavailable("HTTP 503"), result);
  }

  [Fact]
  public async Task RefreshAsync_NetworkFailure_ReturnsUnavailable()
  {
    _handler.Throw(new HttpRequestException("connection refused"));

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshResult.Unavailable("the identity provider can't be reached"), result);
  }

  [Fact]
  public async Task RefreshAsync_Timeout_ReturnsUnavailable()
  {
    // HttpClient reports its own timeout as a TaskCanceledException while the caller's token is not cancelled.
    _handler.Respond(HttpStatusCode.OK, Discovery()).Throw(new TaskCanceledException("timeout", new TimeoutException()));

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshResult.Unavailable("the request timed out"), result);
  }

  [Fact]
  public async Task RefreshAsync_CallerCancels_Throws()
  {
    using (CancellationTokenSource cancelled = new())
    {
      await cancelled.CancelAsync();
      _handler.Throw(new TaskCanceledException());

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateClient().RefreshAsync("refresh-1", cancelled.Token));
    }
  }

  [Fact]
  public async Task RefreshAsync_TokenResponseWithoutAccessToken_ReturnsUnavailable()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery()).Respond(HttpStatusCode.OK, "{}");

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshResult.Unavailable("the token response has no access token"), result);
  }

  [Fact]
  public async Task RefreshAsync_DiscoveryNamesAnotherIssuer_ReturnsUnavailableWithoutPosting()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery(issuer: "http://localhost:8180/realms/other"));

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshOutcome.Unavailable, result.Outcome);
    Assert.Contains("issuer", result.Reason, StringComparison.Ordinal);
    Assert.Single(_handler.Requests);
  }

  [Fact]
  public async Task RefreshAsync_IssuerWithTrailingSlash_IsAccepted()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery(issuer: Authority + "/"))
      .Respond(HttpStatusCode.OK, Json(new Dictionary<string, object> { ["access_token"] = "access-2" }));

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshOutcome.Renewed, result.Outcome);
  }

  [Fact]
  public async Task RefreshAsync_PlainHttpAuthorityNotOnLoopback_ReturnsUnavailableWithoutRequests()
  {
    TokenRefreshResult result = await CreateClient(new Uri("http://keycloak.example/realms/scrinium")).RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshOutcome.Unavailable, result.Outcome);
    Assert.Empty(_handler.Requests);
  }

  [Fact]
  public async Task RefreshAsync_PlainHttpTokenEndpointNotOnLoopback_ReturnsUnavailableWithoutPosting()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery(tokenEndpoint: "http://keycloak.example/token"));

    TokenRefreshResult result = await CreateClient().RefreshAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.Equal(TokenRefreshOutcome.Unavailable, result.Outcome);
    Assert.Single(_handler.Requests);
  }

  [Fact]
  public async Task RevokeAsync_Revoked_PostsTheTokenAndReturnsTrue()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery()).Respond(HttpStatusCode.OK, "");

    bool revoked = await CreateClient().RevokeAsync("refresh-1", TestContext.Current.CancellationToken);

    Assert.True(revoked);
    (HttpMethod method, Uri uri, string? body) = _handler.Requests[1];
    Assert.Equal(HttpMethod.Post, method);
    Assert.Equal(new Uri(RevocationEndpoint), uri);
    Assert.Equal("token=refresh-1&token_type_hint=refresh_token&client_id=scrinium-desktop", body);
  }

  [Fact]
  public async Task RevokeAsync_ServerError_ReturnsFalse()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery()).Respond(HttpStatusCode.InternalServerError, "{}");

    Assert.False(await CreateClient().RevokeAsync("refresh-1", TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RevokeAsync_NetworkFailure_ReturnsFalse()
  {
    _handler.Throw(new HttpRequestException("connection refused"));

    Assert.False(await CreateClient().RevokeAsync("refresh-1", TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RevokeAsync_NoRevocationEndpoint_ReturnsFalseWithoutPosting()
  {
    _handler.Respond(HttpStatusCode.OK, Discovery(revocationEndpoint: null));

    Assert.False(await CreateClient().RevokeAsync("refresh-1", TestContext.Current.CancellationToken));
    Assert.Single(_handler.Requests);
  }

  [Theory]
  [InlineData("https://keycloak.example/realms/scrinium", true)]
  [InlineData("http://localhost:8180/realms/scrinium", true)]
  [InlineData("http://127.0.0.1:8180/realms/scrinium", true)]
  [InlineData("http://keycloak.example/realms/scrinium", false)]
  [InlineData("ftp://localhost/realms/scrinium", false)]
  public void IsAllowedAddress_Scheme_AllowsHttpsAndLoopbackHttpOnly(string address, bool allowed)
  {
    Assert.Equal(allowed, OidcTokenClient.IsAllowedAddress(new Uri(address)));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public async Task RefreshAndRevoke_BlankToken_ThrowArgumentException(string token)
  {
    OidcTokenClient client = CreateClient();

    await Assert.ThrowsAsync<ArgumentException>(() => client.RefreshAsync(token, TestContext.Current.CancellationToken));
    await Assert.ThrowsAsync<ArgumentException>(() => client.RevokeAsync(token, TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Constructor_NullArguments_ThrowArgumentNullException()
  {
    IOptions<ScriniumClientOptions> options = Options.Create(new ScriniumClientOptions());
    IHttpClientFactory factory = new Mock<IHttpClientFactory>().Object;
    Assert.Throws<ArgumentNullException>(() => new OidcTokenClient(null!, options, NullLogger<OidcTokenClient>.Instance)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new OidcTokenClient(factory, null!, NullLogger<OidcTokenClient>.Instance)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new OidcTokenClient(factory, options, null!)); // null! tests the guard.
  }

  private OidcTokenClient CreateClient(Uri? authority = null)
  {
    Mock<IHttpClientFactory> factory = new();
    factory.Setup(f => f.CreateClient(OidcTokenClient.HttpClientName)).Returns(() => new HttpClient(_handler, disposeHandler: false));
    ScriniumClientOptions options = new() { Authority = authority ?? new Uri(Authority) };
    return new OidcTokenClient(factory.Object, Options.Create(options), NullLogger<OidcTokenClient>.Instance);
  }

  private static string Discovery(string issuer = Authority, string tokenEndpoint = TokenEndpoint, string? revocationEndpoint = RevocationEndpoint)
  {
    Dictionary<string, object> document = new()
    {
      ["issuer"] = issuer,
      ["token_endpoint"] = tokenEndpoint,
    };
    if (revocationEndpoint is not null)
    {
      document["revocation_endpoint"] = revocationEndpoint;
    }

    return Json(document);
  }

  private static string Json(Dictionary<string, object> value) => JsonSerializer.Serialize(value);
}