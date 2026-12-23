using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;
using Scrinium.Client.Authentication;
using Scrinium.Client.Status;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class SystemStatusViewModelTests : IDisposable
{
  private static readonly DateTimeOffset Start = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);

  private readonly FakeTimeProvider _time = new(Start);
  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly Mock<IAuthenticationService> _authentication = new();
  private readonly SystemStatusViewModel _viewModel;

  public SystemStatusViewModelTests()
  {
    _authentication.SetupGet(a => a.IsSignedIn).Returns(true);
    _authentication.SetupGet(a => a.SessionEndsAt).Returns(Start.AddMinutes(112));
    _api.Setup(a => a.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new IndexStatus(0, 0, true));
    _viewModel = new SystemStatusViewModel(_api.Object, _authentication.Object, _time);
  }

  [Fact]
  public void Start_SignedIn_ShowsTheIndexStatusAndTheSessionTimerAtOnce()
  {
    _viewModel.Start();

    Assert.Equal((IndexStatusKind.UpToDate, IndexStatusText.UpToDate, true), (_viewModel.IndexKind, _viewModel.IndexText, _viewModel.IsIndexStatusVisible));
    Assert.Equal("Session ends in 1 h 52 min if idle", _viewModel.SessionText);
    Assert.True(_viewModel.IsSessionTimerVisible);
  }

  [Fact]
  public async Task Start_EveryPollInterval_AsksAgainAndCountsTheTimerDown()
  {
    _viewModel.Start();
    _api.Setup(a => a.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new IndexStatus(12, 0, false));

    _time.Advance(SystemStatusViewModel.PollInterval * 4);

    await WaitUntilAsync(() => _viewModel.IsIndexing);
    Assert.Equal("Indexing 12 changes", _viewModel.IndexText);
    Assert.Equal("Session ends in 1 h 51 min if idle", _viewModel.SessionText);
    _api.Verify(a => a.GetIndexStatusAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public void Start_Twice_PollsOnce()
  {
    _viewModel.Start();
    _viewModel.Start();

    _api.Verify(a => a.GetIndexStatusAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RefreshIndexAsync_FailedChanges_SaysSo()
  {
    _api.Setup(a => a.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new IndexStatus(0, 2, true));

    await _viewModel.RefreshIndexAsync(TestContext.Current.CancellationToken);

    Assert.Equal((IndexStatusKind.Failed, true, "2 changes could not be indexed"), (_viewModel.IndexKind, _viewModel.HasIndexFailures, _viewModel.IndexText));
  }

  [Fact]
  public async Task RefreshIndexAsync_ApiProblem_HidesTheIndexStatus()
  {
    await _viewModel.RefreshIndexAsync(TestContext.Current.CancellationToken);
    _api.Setup(a => a.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API cannot be reached."));

    await _viewModel.RefreshIndexAsync(TestContext.Current.CancellationToken);

    Assert.Equal((IndexStatusKind.Unknown, (string?)null, false), (_viewModel.IndexKind, _viewModel.IndexText, _viewModel.IsIndexStatusVisible));
  }

  [Fact]
  public async Task RefreshIndexAsync_SignedOut_AsksNothing()
  {
    _authentication.SetupGet(a => a.IsSignedIn).Returns(false);

    await _viewModel.RefreshIndexAsync(TestContext.Current.CancellationToken);

    _api.Verify(a => a.GetIndexStatusAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void RefreshSession_UnknownEnd_HidesTheTimer()
  {
    _authentication.SetupGet(a => a.SessionEndsAt).Returns((DateTimeOffset?)null);

    _viewModel.RefreshSession();

    Assert.False(_viewModel.IsSessionTimerVisible);
  }

  [Fact]
  public async Task Stop_AfterStart_HidesBothAndStopsAsking()
  {
    _viewModel.Start();

    _viewModel.Stop();
    _time.Advance(SystemStatusViewModel.PollInterval * 3);
    await Task.Yield();

    Assert.False(_viewModel.IsIndexStatusVisible);
    Assert.False(_viewModel.IsSessionTimerVisible);
    _api.Verify(a => a.GetIndexStatusAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SystemStatusViewModel(null!, _authentication.Object, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new SystemStatusViewModel(_api.Object, null!, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new SystemStatusViewModel(_api.Object, _authentication.Object, null!)); // null! tests the guard.
  }

  public void Dispose() => _viewModel.Dispose();

  [Theory]
  [InlineData(1, 1, "2 problems", true)]
  [InlineData(0, 1, "1 problem", false)]
  public async Task SetHealthBadge_On_ShowsTheCountRedWithACriticalOne(int critical, int warning, string text, bool red)
  {
    _api.Setup(a => a.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HealthSummary(Start.UtcDateTime, critical, warning));

    _viewModel.SetHealthBadge(true);
    await WaitUntilAsync(() => _viewModel.IsHealthBadgeVisible);

    Assert.Equal((text, red), (_viewModel.HealthBadgeText, _viewModel.IsHealthBadgeCritical));
  }

  [Fact]
  public async Task SetHealthBadge_NoProblems_Hidden()
  {
    _api.Setup(a => a.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HealthSummary(Start.UtcDateTime, 0, 0));

    _viewModel.SetHealthBadge(true);
    await Task.Yield();

    Assert.False(_viewModel.IsHealthBadgeVisible);
    Assert.Null(_viewModel.HealthBadgeText);
  }

  [Fact]
  public async Task SetHealthBadge_EveryHealthPollInterval_AsksAgain()
  {
    _api.Setup(a => a.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HealthSummary(Start.UtcDateTime, 0, 1));
    _viewModel.SetHealthBadge(true);
    await WaitUntilAsync(() => _viewModel.IsHealthBadgeVisible);
    _api.Setup(a => a.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HealthSummary(Start.UtcDateTime, 0, 3));

    _time.Advance(SystemStatusViewModel.HealthPollInterval);

    await WaitUntilAsync(() => _viewModel.WarningProblems == 3);
    _api.Verify(a => a.GetHealthSummaryAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task SetHealthBadge_Off_HidesItAndStopsAsking()
  {
    _api.Setup(a => a.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HealthSummary(Start.UtcDateTime, 2, 0));
    _viewModel.SetHealthBadge(true);
    await WaitUntilAsync(() => _viewModel.IsHealthBadgeVisible);

    _viewModel.SetHealthBadge(false);
    _time.Advance(SystemStatusViewModel.HealthPollInterval * 2);
    await Task.Yield();

    Assert.False(_viewModel.IsHealthBadgeVisible);
    _api.Verify(a => a.GetHealthSummaryAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RefreshHealthAsync_ApiFails_HidesTheBadge()
  {
    _api.Setup(a => a.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API cannot be reached."));

    await _viewModel.RefreshHealthAsync(TestContext.Current.CancellationToken);

    Assert.False(_viewModel.IsHealthBadgeVisible);
  }

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int i = 0; i < 10_000 && !condition(); i++)
    {
      await Task.Yield();
    }

    Assert.True(condition(), "The condition did not become true.");
  }
}