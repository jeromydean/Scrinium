using System.Buffers.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Authentication;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

public sealed class MainWindowTests
{
  private static readonly IOptions<ScriniumClientOptions> ClientOptions =
    Options.Create(new ScriniumClientOptions { ApiBaseUrl = new Uri("http://api.test/") });

  [AvaloniaTheory]
  [InlineData(ApiStatus.Reachable, "API reachable at http://api.test/.")]
  [InlineData(ApiStatus.SignInRequired, "API reachable at http://api.test/ (sign-in required).")]
  [InlineData(ApiStatus.Error, "The API at http://api.test/ answered with an error.")]
  [InlineData(ApiStatus.Unreachable, "The API at http://api.test/ cannot be reached. Is it running?")]
  public async Task StatusText_CheckFinished_ShowsTheStatusSentence(ApiStatus status, string expected)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      await viewModel.CheckApiCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(expected, Find<TextBlock>(window, "StatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CheckAgainButton_Clicked_ChecksTheApiAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Unreachable)
      .ReturnsAsync(ApiStatus.SignInRequired);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      await viewModel.CheckApiCommand.ExecuteAsync(null);

      Click(window, Find<Button>(window, "CheckAgainButton"));

      apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
      Assert.Equal("API reachable at http://api.test/ (sign-in required).", Find<TextBlock>(window, "StatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CheckingIndicator_WhileProbing_IsVisibleThenHidden()
  {
    TaskCompletionSource<ApiStatus> probe = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).Returns(probe.Task);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      ProgressBar indicator = Find<ProgressBar>(window, "CheckingIndicator");
      Assert.False(indicator.IsVisible);

      Task running = viewModel.CheckApiCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      Assert.True(indicator.IsVisible);

      probe.SetResult(ApiStatus.Reachable);
      await running;
      Dispatcher.UIThread.RunJobs();
      Assert.False(indicator.IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void Title_Always_IsScrinium()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Assert.Equal("Scrinium", window.Title);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_SignInRequired_SavesPng()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.SignInRequired);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      await viewModel.CheckApiCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      string path = ViewCapture.SavePng(window, "main-window-sign-in-required");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void SignInButton_SignedOut_IsShownAndSignedInControlsHidden()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Assert.True(Find<Button>(window, "SignInButton").IsVisible);
      Assert.False(Find<Button>(window, "SignOutButton").IsVisible);
      Assert.False(Find<TextBlock>(window, "SignedInText").IsVisible);
      Assert.False(Find<TextBlock>(window, "SigningInText").IsVisible);
      Assert.False(Find<TextBlock>(window, "SignInErrorText").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SignInButton_Clicked_ShowsSigningInThenTheSignedInUser()
  {
    TaskCompletionSource<SignInResult> pending = new();
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).Returns(pending.Task);
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, flow.Object);
    try
    {
      Button signIn = Find<Button>(window, "SignInButton");

      Click(window, signIn);

      Assert.True(Find<TextBlock>(window, "SigningInText").IsVisible);
      Assert.False(signIn.IsEffectivelyEnabled);
      flow.Verify(f => f.SignInAsync(It.IsAny<CancellationToken>()), Times.Once);

      pending.SetResult(new SignInResult("access-123", null, IdToken("devuser")));
      await WaitForAsync(() => viewModel.IsSignedIn && viewModel.Status == ApiStatus.Reachable);

      Assert.Equal("Signed in as devuser", Find<TextBlock>(window, "SignedInText").Text);
      Assert.True(Find<TextBlock>(window, "SignedInText").IsVisible);
      Assert.True(Find<Button>(window, "SignOutButton").IsVisible);
      Assert.False(signIn.IsVisible);
      Assert.False(Find<TextBlock>(window, "SigningInText").IsVisible);
      Assert.Equal("API reachable at http://api.test/.", Find<TextBlock>(window, "StatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SignInButton_SignInFails_ShowsTheError()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new SignInException("Keycloak can't be reached."));
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object, flow.Object);
    try
    {
      Click(window, Find<Button>(window, "SignInButton"));
      await WaitForAsync(() => viewModel.HasSignInError);

      TextBlock error = Find<TextBlock>(window, "SignInErrorText");
      Assert.True(error.IsVisible);
      Assert.Equal("Keycloak can't be reached.", error.Text);
      Assert.True(Find<Button>(window, "SignInButton").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SignOutButton_Clicked_ShowsSignInAgain()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, IdToken("devuser")));
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Reachable)
      .ReturnsAsync(ApiStatus.SignInRequired);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, flow.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      Click(window, Find<Button>(window, "SignOutButton"));
      await WaitForAsync(() => viewModel.Status == ApiStatus.SignInRequired);

      Assert.True(Find<Button>(window, "SignInButton").IsVisible);
      Assert.False(Find<Button>(window, "SignOutButton").IsVisible);
      Assert.False(Find<TextBlock>(window, "SignedInText").IsVisible);
      Assert.Equal("API reachable at http://api.test/ (sign-in required).", Find<TextBlock>(window, "StatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_SignedIn_SavesPng()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, IdToken("devuser")));
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, flow.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      string path = ViewCapture.SavePng(window, "main-window-signed-in");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  private static (MainWindow Window, MainWindowViewModel ViewModel) Show(IScriniumApiClient apiClient, ISignInFlow? signInFlow = null)
  {
    AuthenticationService authentication = new(
      signInFlow ?? new Mock<ISignInFlow>().Object,
      new InMemoryTokenStore(TimeProvider.System),
      TimeProvider.System);
    MainWindowViewModel viewModel = new(apiClient, authentication, ClientOptions);
    MainWindow window = new() { DataContext = viewModel };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    return (window, viewModel);
  }

  private static T Find<T>(Window window, string name)
    where T : Control =>
    window.FindControl<T>(name) ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");

  // A real mouse click in the middle of the control, so hit testing and IsEnabled are exercised too.
  // Pending layout runs first: a changed status text moves the button.
  private static void Click(Window window, Control control)
  {
    Dispatcher.UIThread.RunJobs();
    Point center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The control is not in the window.");
    window.MouseDown(center, MouseButton.Left);
    window.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }
  // Lets the command's continuations run on the UI thread until the condition holds.
  private static async Task WaitForAsync(Func<bool> condition)
  {
    for (int i = 0; i < 100 && !condition(); i++)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Yield();
    }

    Dispatcher.UIThread.RunJobs();
    Assert.True(condition(), "The condition did not become true.");
  }

  // An unsigned, obviously synthetic ID token; only its payload is read.
  private static string IdToken(string userName)
  {
    string header = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { alg = "none" }));
    string payload = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["preferred_username"] = userName }));
    return $"{header}.{payload}.test-signature";
  }
}