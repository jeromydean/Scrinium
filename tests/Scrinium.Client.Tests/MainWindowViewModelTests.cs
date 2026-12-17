using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public class MainWindowViewModelTests
{
  private static readonly IOptions<ScriniumClientOptions> Options =
    Microsoft.Extensions.Options.Options.Create(new ScriniumClientOptions { ApiBaseUrl = new Uri("http://api.test/") });

  [Fact]
  public void Constructor_Options_ShowsApiUrlAndCheckingText()
  {
    MainWindowViewModel viewModel = new(new Mock<IScriniumApiClient>().Object, Options);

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
    MainWindowViewModel viewModel = new(apiClient.Object, Options);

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
    MainWindowViewModel viewModel = new(apiClient.Object, Options);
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
    MainWindowViewModel viewModel = new(apiClient.Object, Options);
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.Contains(nameof(MainWindowViewModel.StatusText), changed);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(null!, Options)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(new Mock<IScriniumApiClient>().Object, null!)); // null! tests the guard.
  }
}