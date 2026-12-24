using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Authentication;
using Scrinium.Client.Status;

namespace Scrinium.Client.Tests.Authentication;

public class AuthenticationServiceTests
{
  private readonly FakeTimeProvider _time = new();
  private readonly InMemoryTokenStore _store;
  private readonly Mock<ISignInFlow> _flow = new();
  private readonly Mock<ITokenClient> _tokenClient = new();

  public AuthenticationServiceTests()
  {
    _store = new InMemoryTokenStore(_time);
  }

  [Fact]
  public async Task SignInAsync_FlowSucceeds_StoresTokenExpiryAndName()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", TimeSpan.FromMinutes(60), TestTokens.IdToken("user")));
    AuthenticationService service = CreateService();
    DateTimeOffset start = _time.GetUtcNow();

    await service.SignInAsync(TestContext.Current.CancellationToken);

    TokenSession session = Assert.IsType<TokenSession>(_store.Current);
    Assert.Equal("access-123", session.AccessToken);
    Assert.Equal(start.AddMinutes(60), session.ExpiresAt);
    Assert.Equal("user", session.UserName);
    Assert.True(service.IsSignedIn);
    Assert.Equal("user", service.CurrentUser);
  }

  [Fact]
  public async Task SignInAsync_WithRefreshToken_StoresIt()
  {
    await SignInAsync(TimeSpan.FromHours(1));

    Assert.Equal("refresh-1", _store.Current?.RefreshToken);
  }

  [Fact]
  public async Task SignInAsync_JwtRefreshToken_KnowsWhenTheSessionEnds()
  {
    DateTimeOffset end = DateTimeOffset.FromUnixTimeSeconds(1_798_000_000);
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-1", TimeSpan.FromHours(1), null, TestTokens.Jwt(new Dictionary<string, long> { ["exp"] = end.ToUnixTimeSeconds() })));
    AuthenticationService service = CreateService();

    await service.SignInAsync(TestContext.Current.CancellationToken);

    Assert.Equal(end, service.SessionEndsAt);
  }

  [Fact]
  public async Task SessionEndsAt_ShortAccessTokenLongerRefreshToken_FollowsTheRefreshToken()
  {
    // POC-3 shortens access tokens to 5 minutes with a 30-minute idle timeout: the label must show the session's end, not the access token's.
    DateTimeOffset start = _time.GetUtcNow();
    DateTimeOffset end = start.AddMinutes(30);
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-1", TimeSpan.FromMinutes(5), null, TestTokens.Jwt(new Dictionary<string, long> { ["exp"] = end.ToUnixTimeSeconds() })));
    AuthenticationService service = CreateService();

    await service.SignInAsync(TestContext.Current.CancellationToken);

    Assert.Equal(end, service.SessionEndsAt);
    Assert.Equal("Session ends in 30 min if idle", SessionTimeText.For(service.SessionEndsAt, start));
  }

  [Fact]
  public async Task SessionEndsAt_OpaqueRefreshTokenOrSignedOut_IsNull()
  {
    AuthenticationService service = await SignInAsync(TimeSpan.FromHours(1));
    Assert.Null(service.SessionEndsAt);

    await service.SignOutAsync(TestContext.Current.CancellationToken);

    Assert.Null(service.SessionEndsAt);
  }

  [Fact]
  public async Task GetAccessTokenAsync_RenewedWithANewJwtRefreshToken_MovesTheSessionEnd()
  {
    DateTimeOffset end = DateTimeOffset.FromUnixTimeSeconds(1_798_007_200);
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>()))
      .ReturnsAsync(TokenRefreshResult.Renewed(new SignInResult("access-2", TimeSpan.FromHours(1), null, TestTokens.Jwt(new Dictionary<string, long> { ["exp"] = end.ToUnixTimeSeconds() }))));
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromMinutes(5));

    await service.GetAccessTokenAsync(TestContext.Current.CancellationToken);

    Assert.Equal(end, service.SessionEndsAt);
  }

  [Fact]
  public async Task SignInAsync_NoExpiryNoIdToken_StoresWithoutBoth()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, null));
    AuthenticationService service = CreateService();

    await service.SignInAsync(TestContext.Current.CancellationToken);

    Assert.True(service.IsSignedIn);
    Assert.Null(service.CurrentUser);
    Assert.Null(_store.Current?.ExpiresAt);
  }

  [Fact]
  public async Task SignInAsync_FlowSucceeds_RaisesSignedInChanged()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, null));
    AuthenticationService service = CreateService();
    int raised = 0;
    service.SignedInChanged += (_, _) => raised++;

    await service.SignInAsync(TestContext.Current.CancellationToken);

    Assert.Equal(1, raised);
  }

  [Fact]
  public async Task SignInAsync_FlowFails_RethrowsAndStoresNothing()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new SignInException("Keycloak can't be reached."));
    AuthenticationService service = CreateService();

    SignInException ex = await Assert.ThrowsAsync<SignInException>(() => service.SignInAsync(TestContext.Current.CancellationToken));

    Assert.Equal("Keycloak can't be reached.", ex.Message);
    Assert.False(service.IsSignedIn);
  }

  [Fact]
  public async Task SignInAsync_DialogClosed_RethrowsCancellationAndStoresNothing()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
    AuthenticationService service = CreateService();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SignInAsync(TestContext.Current.CancellationToken));

    Assert.False(service.IsSignedIn);
  }

  [Fact]
  public async Task IsSignedIn_TokenExpired_IsFalse()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", TimeSpan.FromMinutes(5), null));
    AuthenticationService service = CreateService();
    await service.SignInAsync(TestContext.Current.CancellationToken);

    _time.Advance(TimeSpan.FromMinutes(5));

    Assert.False(service.IsSignedIn);
  }

  [Fact]
  public async Task IsSignedIn_TokenExpiredWithRefreshToken_IsTrue()
  {
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));

    _time.Advance(TimeSpan.FromHours(1));

    Assert.True(service.IsSignedIn);
  }

  [Fact]
  public async Task SignOutAsync_SignedIn_ClearsTheStoreAndRaisesSignedInChanged()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, null));
    AuthenticationService service = CreateService();
    await service.SignInAsync(TestContext.Current.CancellationToken);
    int raised = 0;
    service.SignedInChanged += (_, _) => raised++;

    await service.SignOutAsync(TestContext.Current.CancellationToken);

    Assert.Null(_store.Current);
    Assert.False(service.IsSignedIn);
    Assert.Equal(1, raised);
  }

  [Fact]
  public async Task SignOutAsync_WithRefreshToken_SignsOutBeforeTheRevocationCompletes()
  {
    TaskCompletionSource<bool> revocation = new();
    _tokenClient.Setup(c => c.RevokeAsync("refresh-1", It.IsAny<CancellationToken>())).Returns(revocation.Task);
    AuthenticationService service = await SignInAsync(TimeSpan.FromHours(1));
    int raised = 0;
    service.SignedInChanged += (_, _) => raised++;

    Task signingOut = service.SignOutAsync(TestContext.Current.CancellationToken);

    Assert.False(signingOut.IsCompleted);
    Assert.Null(_store.Current);
    Assert.Equal(1, raised);
    revocation.SetResult(true);
    await signingOut;
    _tokenClient.Verify(c => c.RevokeAsync("refresh-1", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SignOutAsync_RevocationFails_DoesNotThrow()
  {
    _tokenClient.Setup(c => c.RevokeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
    AuthenticationService service = await SignInAsync(TimeSpan.FromHours(1));

    await service.SignOutAsync(TestContext.Current.CancellationToken);

    Assert.False(service.IsSignedIn);
  }

  [Fact]
  public async Task SignOutAsync_NoRefreshToken_RevokesNothing()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, null));
    AuthenticationService service = CreateService();
    await service.SignInAsync(TestContext.Current.CancellationToken);

    await service.SignOutAsync(TestContext.Current.CancellationToken);

    _tokenClient.Verify(c => c.RevokeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetAccessTokenAsync_NobodySignedIn_ReturnsNull()
  {
    Assert.Null(await CreateService().GetAccessTokenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetAccessTokenAsync_FreshToken_ReturnsItWithoutRefreshing()
  {
    AuthenticationService service = await SignInAsync(TimeSpan.FromHours(1));

    string? token = await service.GetAccessTokenAsync(TestContext.Current.CancellationToken);

    Assert.Equal("access-1", token);
    _tokenClient.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetAccessTokenAsync_JustOutsideTheMargin_DoesNotRefresh()
  {
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromMinutes(5) - AuthenticationService.RenewalMargin - TimeSpan.FromSeconds(1));

    Assert.Equal("access-1", await service.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    _tokenClient.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetAccessTokenAsync_WithinTheMargin_RenewsAndStoresTheNewTokens()
  {
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>()))
      .ReturnsAsync(TokenRefreshResult.Renewed(new SignInResult("access-2", TimeSpan.FromHours(1), TestTokens.IdToken("user"), "refresh-2")));
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromMinutes(5) - AuthenticationService.RenewalMargin);

    string? token = await service.GetAccessTokenAsync(TestContext.Current.CancellationToken);

    Assert.Equal("access-2", token);
    TokenSession session = Assert.IsType<TokenSession>(_store.Current);
    Assert.Equal("access-2", session.AccessToken);
    Assert.Equal(_time.GetUtcNow().AddHours(1), session.ExpiresAt);
    Assert.Equal("refresh-2", session.RefreshToken);
    Assert.Equal("user", session.UserName);
  }

  [Fact]
  public async Task GetAccessTokenAsync_RenewedWithoutRotationOrIdToken_KeepsTheRefreshTokenAndName()
  {
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>()))
      .ReturnsAsync(TokenRefreshResult.Renewed(new SignInResult("access-2", TimeSpan.FromHours(1), null, null)));
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromHours(2));

    Assert.Equal("access-2", await service.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    Assert.Equal("refresh-1", _store.Current?.RefreshToken);
    Assert.Equal("user", _store.Current?.UserName);
  }

  [Fact]
  public async Task GetAccessTokenAsync_SessionEnded_ClearsTheSessionRaisesBothEventsAndReturnsNull()
  {
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).ReturnsAsync(TokenRefreshResult.SessionEnded("invalid_grant"));
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    int changed = 0;
    int ended = 0;
    service.SignedInChanged += (_, _) => changed++;
    service.SessionEnded += (_, _) => ended++;
    _time.Advance(TimeSpan.FromMinutes(10));

    string? token = await service.GetAccessTokenAsync(TestContext.Current.CancellationToken);

    Assert.Null(token);
    Assert.Null(_store.Current);
    Assert.False(service.IsSignedIn);
    Assert.Equal(1, changed);
    Assert.Equal(1, ended);
  }

  [Fact]
  public async Task GetAccessTokenAsync_UnavailableBeforeExpiry_KeepsTheSessionAndReturnsTheOldToken()
  {
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).ReturnsAsync(TokenRefreshResult.Unavailable("HTTP 503"));
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromMinutes(4.5));

    Assert.Equal("access-1", await service.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    Assert.True(service.IsSignedIn);
  }

  [Fact]
  public async Task GetAccessTokenAsync_UnavailableAfterExpiry_KeepsTheSessionReturnsNullAndTriesAgainNextTime()
  {
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).ReturnsAsync(TokenRefreshResult.Unavailable("HTTP 503"));
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromMinutes(10));

    Assert.Null(await service.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    Assert.Null(await service.GetAccessTokenAsync(TestContext.Current.CancellationToken));

    Assert.True(service.IsSignedIn);
    _tokenClient.Verify(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task GetAccessTokenAsync_TwoConcurrentCalls_ShareOneRenewal()
  {
    TaskCompletionSource<TokenRefreshResult> refresh = new();
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).Returns(refresh.Task);
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromMinutes(10));

    Task<string?> first = service.GetAccessTokenAsync(TestContext.Current.CancellationToken);
    Task<string?> second = service.GetAccessTokenAsync(TestContext.Current.CancellationToken);
    refresh.SetResult(TokenRefreshResult.Renewed(new SignInResult("access-2", TimeSpan.FromHours(1), null, "refresh-2")));

    Assert.Equal("access-2", await first);
    Assert.Equal("access-2", await second);
    _tokenClient.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RenewAsync_FreshToken_StoresANewOneAndReturnsTrue()
  {
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>()))
      .ReturnsAsync(TokenRefreshResult.Renewed(new SignInResult("access-2", TimeSpan.FromHours(1), null, "refresh-2")));
    AuthenticationService service = await SignInAsync(TimeSpan.FromHours(1));

    Assert.True(await service.RenewAsync(TestContext.Current.CancellationToken));

    Assert.Equal(("access-2", "refresh-2"), (_store.Current?.AccessToken, _store.Current?.RefreshToken));
  }

  [Fact]
  public async Task RenewAsync_RenewalAlreadyRunning_JoinsIt()
  {
    TaskCompletionSource<TokenRefreshResult> refresh = new();
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).Returns(refresh.Task);
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromMinutes(10));

    Task<string?> token = service.GetAccessTokenAsync(TestContext.Current.CancellationToken);
    Task<bool> renewed = service.RenewAsync(TestContext.Current.CancellationToken);
    refresh.SetResult(TokenRefreshResult.Renewed(new SignInResult("access-2", TimeSpan.FromHours(1), null, "refresh-2")));

    Assert.True(await renewed);
    Assert.Equal("access-2", await token);
    _tokenClient.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task RenewAsync_SignedOutOrNoRefreshToken_ReturnsFalseWithoutAsking(bool signedIn)
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, null));
    AuthenticationService service = CreateService();
    if (signedIn)
    {
      await service.SignInAsync(TestContext.Current.CancellationToken);
    }

    Assert.False(await service.RenewAsync(TestContext.Current.CancellationToken));

    _tokenClient.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task RenewAsync_Unavailable_ReturnsFalseAndKeepsTheSession()
  {
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).ReturnsAsync(TokenRefreshResult.Unavailable("HTTP 503"));
    AuthenticationService service = await SignInAsync(TimeSpan.FromHours(1));

    Assert.False(await service.RenewAsync(TestContext.Current.CancellationToken));

    Assert.Equal("access-1", _store.Current?.AccessToken);
  }

  [Fact]
  public async Task RenewAsync_RefreshTokenRefused_ReturnsFalseAndEndsTheSession()
  {
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).ReturnsAsync(TokenRefreshResult.SessionEnded("invalid_grant"));
    AuthenticationService service = await SignInAsync(TimeSpan.FromHours(1));
    int ended = 0;
    service.SessionEnded += (_, _) => ended++;

    Assert.False(await service.RenewAsync(TestContext.Current.CancellationToken));

    Assert.Equal(1, ended);
    Assert.False(service.IsSignedIn);
  }

  [Fact]
  public async Task GetAccessTokenAsync_SignedOutDuringRenewal_DiscardsTheRenewedTokens()
  {
    TaskCompletionSource<TokenRefreshResult> refresh = new();
    _tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).Returns(refresh.Task);
    _tokenClient.Setup(c => c.RevokeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    AuthenticationService service = await SignInAsync(TimeSpan.FromMinutes(5));
    _time.Advance(TimeSpan.FromMinutes(10));

    Task<string?> pending = service.GetAccessTokenAsync(TestContext.Current.CancellationToken);
    await service.SignOutAsync(TestContext.Current.CancellationToken);
    refresh.SetResult(TokenRefreshResult.Renewed(new SignInResult("access-2", TimeSpan.FromHours(1), null, "refresh-2")));

    Assert.Null(await pending);
    Assert.Null(_store.Current);
  }

  [Fact]
  public async Task GetAccessTokenAsync_ExpiredWithoutRefreshToken_ReturnsNullWithoutRefreshing()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", TimeSpan.FromMinutes(5), null));
    AuthenticationService service = CreateService();
    await service.SignInAsync(TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromMinutes(10));

    Assert.Null(await service.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    _tokenClient.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetAccessTokenAsync_WithinTheMarginWithoutRefreshToken_ReturnsTheStillValidToken()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", TimeSpan.FromMinutes(5), null));
    AuthenticationService service = CreateService();
    await service.SignInAsync(TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromMinutes(4.5));

    Assert.Equal("access-123", await service.GetAccessTokenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    NullLogger<AuthenticationService> logger = NullLogger<AuthenticationService>.Instance;
    Assert.Throws<ArgumentNullException>(() => new AuthenticationService(null!, _store, _tokenClient.Object, _time, logger)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new AuthenticationService(_flow.Object, null!, _tokenClient.Object, _time, logger)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new AuthenticationService(_flow.Object, _store, null!, _time, logger)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new AuthenticationService(_flow.Object, _store, _tokenClient.Object, null!, logger)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new AuthenticationService(_flow.Object, _store, _tokenClient.Object, _time, null!)); // null! tests the guard.
  }

  private AuthenticationService CreateService() => new(_flow.Object, _store, _tokenClient.Object, _time, NullLogger<AuthenticationService>.Instance);

  // Signs in as user with "access-1" (valid for lifetime) and "refresh-1".
  private async Task<AuthenticationService> SignInAsync(TimeSpan lifetime)
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-1", lifetime, TestTokens.IdToken("user"), "refresh-1"));
    AuthenticationService service = CreateService();
    await service.SignInAsync(TestContext.Current.CancellationToken);
    return service;
  }
}