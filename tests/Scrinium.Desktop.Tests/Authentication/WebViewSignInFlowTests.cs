using Avalonia.Controls.OAuth2.MetadataClient;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Authentication;
using Scrinium.Desktop.Authentication;

namespace Scrinium.Desktop.Tests.Authentication;

// The dialog itself can't run headless; these tests cover the adapter's own logic.
public sealed class WebViewSignInFlowTests
{
  public static TheoryData<Exception, string> MappedFailures => new()
  {
    { new HttpRequestException("connection refused"), "Keycloak can't be reached." },
    { new TaskCanceledException("timed out", new TimeoutException()), "Keycloak can't be reached." },
    { new InvalidOperationException("access_denied: User denied access"), "Sign-in failed: access_denied: User denied access" },
    { new ArgumentException("Issuer must be an https URL, but was 'http://id.example/'."), "Sign-in failed: Issuer must be an https URL, but was 'http://id.example/'." },
    { new PlatformNotSupportedException("WebAuthenticatorMode.NativeWebDialog is not supported"), "The sign-in window can't be opened: WebAuthenticatorMode.NativeWebDialog is not supported" },
  };

  [Theory]
  [MemberData(nameof(MappedFailures))]
  public void ToSignInException_Failure_GivesItsSentenceAndKeepsTheCause(Exception failure, string expected)
  {
    SignInException mapped = Assert.IsType<SignInException>(WebViewSignInFlow.ToSignInException(failure));

    Assert.Equal(expected, mapped.Message);
    Assert.Same(failure, mapped.InnerException);
  }

  [Fact]
  public void ToSignInException_DialogClosed_PassesThrough()
  {
    Assert.Null(WebViewSignInFlow.ToSignInException(new OperationCanceledException()));
  }

  [Fact]
  public void ToSignInException_AlreadySignInException_PassesThrough()
  {
    Assert.Null(WebViewSignInFlow.ToSignInException(new SignInException("Sign-in failed: the server returned no access token.")));
  }

  [Fact]
  public void ToResult_FullResponse_MapsTokensAndLifetime()
  {
    SignInResult result = WebViewSignInFlow.ToResult(
      new OAuth2TokenResponse { AccessToken = "access-123", ExpiresIn = 3600, IdToken = "id-token", RefreshToken = "refresh-123" });

    Assert.Equal(new SignInResult("access-123", TimeSpan.FromHours(1), "id-token", "refresh-123"), result);
  }

  [Fact]
  public void ToResult_NoLifetimeNoIdTokenNoRefreshToken_LeavesThemNull()
  {
    Assert.Equal(new SignInResult("access-123", null, null, null), WebViewSignInFlow.ToResult(new OAuth2TokenResponse { AccessToken = "access-123" }));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  public void ToResult_NoAccessToken_ThrowsSignInException(string? accessToken)
  {
    SignInException ex = Assert.Throws<SignInException>(() => WebViewSignInFlow.ToResult(new OAuth2TokenResponse { AccessToken = accessToken! })); // null! tests the check.

    Assert.Equal("Sign-in failed: the server returned no access token.", ex.Message);
  }

  [Fact]
  public async Task SignInAsync_NoMainWindow_ThrowsSignInExceptionWithoutCallingKeycloak()
  {
    Mock<IHttpClientFactory> httpClientFactory = new();
    WebViewSignInFlow flow = new(httpClientFactory.Object, Options.Create(new ScriniumClientOptions()), () => null);

    SignInException ex = await Assert.ThrowsAsync<SignInException>(() => flow.SignInAsync(TestContext.Current.CancellationToken));

    Assert.Equal("The sign-in window can't be opened: the main window isn't shown.", ex.Message);
    httpClientFactory.Verify(f => f.CreateClient(It.IsAny<string>()), Times.Never);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    IOptions<ScriniumClientOptions> options = Options.Create(new ScriniumClientOptions());
    IHttpClientFactory factory = new Mock<IHttpClientFactory>().Object;

    Assert.Throws<ArgumentNullException>(() => new WebViewSignInFlow(null!, options, () => null)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new WebViewSignInFlow(factory, null!, () => null)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new WebViewSignInFlow(factory, options, null!)); // null! tests the guard.
  }
}