using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Authentication;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public class MainWindowViewModelTests
{
  private static readonly IOptions<ScriniumClientOptions> Options =
    Microsoft.Extensions.Options.Options.Create(new ScriniumClientOptions { ApiBaseUrl = new Uri("http://api.test/") });

  [Fact]
  public void Constructor_Options_ShowsApiUrlAndCheckingText()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    Assert.Equal("http://api.test/", viewModel.ApiBaseUrl);
    Assert.Null(viewModel.Status);
    Assert.Equal("Checking the API at http://api.test/...", viewModel.StatusText);
  }

  [Theory]
  [InlineData(ApiStatus.Reachable, "API reachable at http://api.test/.")]
  [InlineData(ApiStatus.SignInRequired, "API reachable at http://api.test/ (sign-in required).")]
  [InlineData(ApiStatus.Error, "The API at http://api.test/ answered with an error.")]
  [InlineData(ApiStatus.Unreachable, "The API at http://api.test/ cannot be reached. Is it running?")]
  public async Task CheckApiCommand_ProbeResult_SetsStatusAndText(ApiStatus status, string expectedText)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.Equal(status, viewModel.Status);
    Assert.Equal(expectedText, viewModel.StatusText);
    Assert.False(viewModel.IsChecking);
  }

  [Fact]
  public async Task CheckApiCommand_WhileProbing_IsCheckingAndStatusCleared()
  {
    TaskCompletionSource<ApiStatus> probe = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Unreachable)
      .Returns(probe.Task);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());
    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Task running = viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsChecking);
    Assert.Null(viewModel.Status);
    probe.SetResult(ApiStatus.SignInRequired);
    await running;
    Assert.False(viewModel.IsChecking);
    Assert.Equal(ApiStatus.SignInRequired, viewModel.Status);
  }

  [Fact]
  public async Task CheckApiCommand_StatusChanges_RaisesStatusTextChanged()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.Contains(nameof(MainWindowViewModel.StatusText), changed);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(null!, CreateAuthentication(new Mock<ISignInFlow>()), Options)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(new Mock<IScriniumApiClient>().Object, null!, Options)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(new Mock<IScriniumApiClient>().Object, CreateAuthentication(new Mock<ISignInFlow>()), null!)); // null! tests the guard.
  }
  [Fact]
  public void Constructor_NobodySignedIn_IsSignedOut()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    Assert.False(viewModel.IsSignedIn);
    Assert.True(viewModel.IsSignedOut);
    Assert.Null(viewModel.SignedInAs);
    Assert.Null(viewModel.SignInError);
  }

  [Fact]
  public async Task SignInCommand_Succeeds_ShowsUserAndChecksTheApiAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", TimeSpan.FromHours(1), TestTokens.IdToken("devuser")));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsSignedIn);
    Assert.False(viewModel.IsSignedOut);
    Assert.Equal("Signed in as devuser", viewModel.SignedInAs);
    Assert.Equal(ApiStatus.Reachable, viewModel.Status);
    apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SignInCommand_NoUserName_ShowsSignedIn()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, null));
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.Equal("Signed in", viewModel.SignedInAs);
  }

  [Fact]
  public async Task SignInCommand_Fails_SetsSignInErrorAndStaysSignedOut()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new SignInException("Keycloak can't be reached."));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.Equal("Keycloak can't be reached.", viewModel.SignInError);
    Assert.True(viewModel.HasSignInError);
    Assert.False(viewModel.IsSignedIn);
    Assert.False(viewModel.IsSigningIn);
    apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SignInCommand_DialogClosed_NoErrorAndStaysSignedOut()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.Null(viewModel.SignInError);
    Assert.False(viewModel.IsSignedIn);
    Assert.False(viewModel.IsSigningIn);
  }

  [Fact]
  public async Task SignInCommand_AfterAFailure_ClearsTheOldError()
  {
    TaskCompletionSource<SignInResult> second = new();
    Mock<ISignInFlow> flow = new();
    flow.SetupSequence(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ThrowsAsync(new SignInException("Sign-in failed: access_denied"))
      .Returns(second.Task);
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), flow);
    await viewModel.SignInCommand.ExecuteAsync(null);

    Task running = viewModel.SignInCommand.ExecuteAsync(null);

    Assert.Null(viewModel.SignInError);
    second.SetResult(new SignInResult("access-123", null, null));
    await running;
  }

  [Fact]
  public async Task SignInCommand_WhilePending_IsSigningInAndCannotRunAgain()
  {
    TaskCompletionSource<SignInResult> pending = new();
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).Returns(pending.Task);
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), flow);

    Task running = viewModel.SignInCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsSigningIn);
    Assert.False(viewModel.SignInCommand.CanExecute(null));
    pending.SetResult(new SignInResult("access-123", null, null));
    await running;
    Assert.False(viewModel.IsSigningIn);
    Assert.True(viewModel.SignInCommand.CanExecute(null));
  }

  [Fact]
  public async Task SignOutCommand_SignedIn_ClearsStateAndChecksTheApiAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Reachable)
      .ReturnsAsync(ApiStatus.SignInRequired);
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", null, TestTokens.IdToken("devuser")));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);
    await viewModel.SignInCommand.ExecuteAsync(null);

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.False(viewModel.IsSignedIn);
    Assert.Null(viewModel.SignedInAs);
    Assert.Equal(ApiStatus.SignInRequired, viewModel.Status);
    apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  private static AuthenticationService CreateAuthentication(Mock<ISignInFlow> flow)
  {
    FakeTimeProvider time = new();
    return new AuthenticationService(flow.Object, new InMemoryTokenStore(time), time);
  }

  private static MainWindowViewModel CreateViewModel(Mock<IScriniumApiClient> apiClient, Mock<ISignInFlow> flow) =>
    new(apiClient.Object, CreateAuthentication(flow), Options);
}