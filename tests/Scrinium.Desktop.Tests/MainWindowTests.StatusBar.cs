using System.Buffers.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// UI-29: the status bar's index status and session timer.
public sealed partial class MainWindowTests
{
  private static readonly DateTimeOffset StatusNow = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);

  [AvaloniaTheory]
  [InlineData(0, 0, "Search index up to date", "indexStatus")]
  [InlineData(1234, 0, "Indexing 1,234 changes", "indexing")]
  [InlineData(0, 2, "2 changes could not be indexed", "failed")]
  public async Task IndexStatus_SignedIn_ShowsWhatTheApiSays(int pending, int failed, string expected, string iconClass)
  {
    Mock<IScriniumApiClient> apiClient = StatusApi(new IndexStatus(pending, failed, pending == 0));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), statusClock: new FakeTimeProvider(StatusNow));
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.SystemStatus.IsIndexStatusVisible);
      Dispatcher.UIThread.RunJobs();

      Assert.True(Find<Control>(window, "IndexStatusPanel").IsVisible);
      Assert.Equal(expected, Find<TextBlock>(window, "IndexStatusText").Text);
      Assert.Contains(iconClass, Find<Control>(window, "IndexStatusIcon").Classes);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task StatusBar_SignedInThenOut_ShowsTheSessionTimerAndHidesBoth()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", TimeSpan.FromMinutes(5), IdToken("devuser"), RefreshToken(StatusNow.AddMinutes(112))));
    (MainWindow window, MainWindowViewModel viewModel) = Show(StatusApi(new IndexStatus(0, 0, true)).Object, flow.Object, statusClock: new FakeTimeProvider(StatusNow));
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.SystemStatus.IsIndexStatusVisible);
      Dispatcher.UIThread.RunJobs();
      TextBlock timer = Find<TextBlock>(window, "SessionTimerText");
      Assert.True(timer.IsVisible);
      Assert.Equal("Session ends in 1 h 52 min if idle", timer.Text);
      ViewCapture.SavePng(window, "status-bar-signed-in");

      await viewModel.SignOutCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.False(timer.IsVisible);
      Assert.False(Find<Control>(window, "IndexStatusPanel").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task IndexStatus_ApiCannotAnswer_IsHidden()
  {
    Mock<IScriniumApiClient> apiClient = StatusApi(new IndexStatus(0, 0, true));
    apiClient.Setup(c => c.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API cannot be reached."));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), statusClock: new FakeTimeProvider(StatusNow));
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.False(Find<Control>(window, "IndexStatusPanel").IsVisible);
      Assert.False(Find<TextBlock>(window, "SessionTimerText").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  private static Mock<IScriniumApiClient> StatusApi(IndexStatus status)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    return apiClient;
  }

  private static string RefreshToken(DateTimeOffset expires)
  {
    string header = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { alg = "none" }));
    string payload = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, long> { ["exp"] = expires.ToUnixTimeSeconds() }));
    return string.Join('.', header, payload, "test-signature");
  }
}