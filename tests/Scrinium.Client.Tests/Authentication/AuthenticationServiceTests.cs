using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Authentication;

namespace Scrinium.Client.Tests.Authentication;

public class AuthenticationServiceTests
{
  private readonly FakeTimeProvider _time = new();
  private readonly InMemoryTokenStore _store;
  private readonly Mock<ISignInFlow> _flow = new();

  public AuthenticationServiceTests()
  {
    _store = new InMemoryTokenStore(_time);
  }

  [Fact]
  public async Task SignInAsync_FlowSucceeds_StoresTokenExpiryAndName()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", TimeSpan.FromMinutes(60), TestTokens.IdToken("devuser")));
    AuthenticationService service = CreateService();
    DateTimeOffset start = _time.GetUtcNow();

    await service.SignInAsync(TestContext.Current.CancellationToken);

    TokenSession session = Assert.IsType<TokenSession>(_store.Current);
    Assert.Equal("access-123", session.AccessToken);
    Assert.Equal(start.AddMinutes(60), session.ExpiresAt);
    Assert.Equal("devuser", session.UserName);
    Assert.True(service.IsSignedIn);
    Assert.Equal("devuser", service.CurrentUser);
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
  public async Task SignOut_SignedIn_ClearsTheStoreAndRaisesSignedInChanged()
  {
    _flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, null));
    AuthenticationService service = CreateService();
    await service.SignInAsync(TestContext.Current.CancellationToken);
    int raised = 0;
    service.SignedInChanged += (_, _) => raised++;

    service.SignOut();

    Assert.Null(_store.Current);
    Assert.False(service.IsSignedIn);
    Assert.Equal(1, raised);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new AuthenticationService(null!, _store, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new AuthenticationService(_flow.Object, null!, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new AuthenticationService(_flow.Object, _store, null!)); // null! tests the guard.
  }

  private AuthenticationService CreateService() => new(_flow.Object, _store, _time);
}