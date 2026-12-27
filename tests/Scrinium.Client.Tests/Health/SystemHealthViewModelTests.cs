using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Health;

public sealed class SystemHealthViewModelTests : IDisposable
{
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(HealthTestData.CheckedAt));
  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly SystemHealthViewModel _viewModel;
  private int _polls;

  public SystemHealthViewModelTests()
  {
    _time.SetLocalTimeZone(TimeZoneInfo.Utc);

    // Each answer is taken when asked: the fake clock's time.
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => HealthTestData.Report(backlog: ++_polls, checkedAt: _time.GetUtcNow().UtcDateTime));
    _api.Setup(a => a.GetOutboxAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Outbox());
    _api.Setup(a => a.GetUploadStatsAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Uploads());
    _api.Setup(a => a.GetStageTimesAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Stages());
    _viewModel = new SystemHealthViewModel(_api.Object, _time);
  }

  public void Dispose() => _viewModel.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task RefreshAsync_NoProblems_EverythingLooksFineWithTheCheckTime()
  {
    await _viewModel.RefreshAsync(ct: Ct);

    Assert.True(_viewModel.IsAllFine);
    Assert.Empty(_viewModel.Problems);
    Assert.Equal("Last checked 14:00:00", _viewModel.CheckedText);
  }

  [Fact]
  public async Task RefreshAsync_Problems_WorstFirstWithSinceAndTheirButtons()
  {
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Report(
      [HealthTestData.Problem("no-instance", "critical", "open-services"), HealthTestData.Problem("dead-letters", "warning", "retry-dead-letters", HealthTestData.CheckedAt.AddMinutes(-58))]));

    await _viewModel.RefreshAsync(ct: Ct);

    Assert.False(_viewModel.IsAllFine);
    Assert.Collection(
      _viewModel.Problems,
      p => Assert.Equal(("no-instance", true, "Show services", "since 13:30"), (p.Problem.Code, p.IsCritical, p.ActionText, p.SinceText)),
      p => Assert.Equal(("dead-letters", false, "Retry all", "since 13:02"), (p.Problem.Code, p.IsCritical, p.ActionText, p.SinceText)));
  }

  [Theory]
  [InlineData("start-rebuild", HealthNavigation.StartRebuild)]
  [InlineData("open-search-index", HealthNavigation.SearchIndex)]
  [InlineData("open-processing", HealthNavigation.FailedUploads)]
  [InlineData("open-services", HealthNavigation.Services)]
  public void ActCommand_Action_AsksToNavigate(string action, HealthNavigation expected)
  {
    List<HealthNavigation> asked = [];
    _viewModel.NavigationRequested += (_, where) => asked.Add(where);

    _viewModel.ActCommand.Execute(new HealthProblemItem(HealthTestData.Problem(action: action), null));

    Assert.Equal([expected], asked);
  }

  [Fact]
  public async Task ActCommand_RetryDeadLetters_AsksToConfirmRetryingAll()
  {
    _api.Setup(a => a.GetOutboxAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Outbox(HealthTestData.DeadLetters("a", 2), HealthTestData.DeadLetters("b", 3)));
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);

    _viewModel.ActCommand.Execute(new HealthProblemItem(HealthTestData.Problem(), null));

    Assert.Equal(new RetryChoice(null, 5), _viewModel.PendingRetry);
    Assert.Equal("Retry all 5 deliveries that could not be delivered?", _viewModel.PendingRetry?.Question);
  }

  [Fact]
  public async Task RefreshAsync_SilentAndStoppedInstances_ShowsThemAsSuchInServiceOrder()
  {
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Report(
      instances: [HealthTestData.Instance("processing", "stopped"), HealthTestData.Instance("worker", "silent"), HealthTestData.Instance("api")]));

    await _viewModel.RefreshAsync(ct: Ct);

    Assert.Collection(
      _viewModel.Services,
      s => Assert.Equal(("API", "Running"), (s.ServiceName, s.StateText)),
      s => Assert.Equal(("Worker", true, "Not answering"), (s.ServiceName, s.IsSilent, s.StateText)),
      s => Assert.Equal(("Processing worker", true, "Stopped"), (s.ServiceName, s.IsStopped, s.StateText)));
  }

  [Fact]
  public async Task IsShown_EveryPoll_AddsALivePoint()
  {
    _viewModel.IsShown = true;
    await WaitUntilAsync(() => _viewModel.LivePoints.Count == 1);

    _time.Advance(SystemHealthViewModel.PollInterval);
    await WaitUntilAsync(() => _viewModel.LivePoints.Count == 2);

    Assert.Equal([1, 2], _viewModel.LivePoints.Select(p => p.IndexBacklog));
  }

  [Fact]
  public async Task RefreshAsync_ClockInAnotherZone_LivePointUsesTheClocksLocalTime()
  {
    _time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Plus5", TimeSpan.FromHours(5), "Plus5", "Plus5"));

    await _viewModel.RefreshAsync(ct: Ct);

    LivePoint point = Assert.Single(_viewModel.LivePoints);
    Assert.Equal(HealthTestData.CheckedAt.AddHours(5), point.LocalAt);
  }

  [Fact]
  public async Task RefreshAsync_PointsOlderThanTheWindow_Dropped()
  {
    await _viewModel.RefreshAsync(ct: Ct);
    _time.Advance(SystemHealthViewModel.LiveWindow);
    await _viewModel.RefreshAsync(ct: Ct);
    _time.Advance(TimeSpan.FromSeconds(1));

    await _viewModel.RefreshAsync(ct: Ct);

    Assert.Equal([2, 3], _viewModel.LivePoints.Select(p => p.IndexBacklog));
  }

  [Fact]
  public async Task IsShown_Hidden_StopsPollingAndForgetsTheLiveChart()
  {
    _viewModel.IsShown = true;
    await WaitUntilAsync(() => _viewModel.LivePoints.Count == 1);

    _viewModel.IsShown = false;
    _time.Advance(SystemHealthViewModel.PollInterval * 3);
    await Task.Yield();

    Assert.Empty(_viewModel.LivePoints);
    _api.Verify(a => a.GetHealthAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RefreshAsync_SlowParts_AskedAgainOnlyAfterTheSlowInterval()
  {
    await _viewModel.RefreshAsync(ct: Ct);
    _time.Advance(SystemHealthViewModel.PollInterval);
    await _viewModel.RefreshAsync(ct: Ct);
    _time.Advance(SystemHealthViewModel.SlowPollInterval);
    await _viewModel.RefreshAsync(ct: Ct);

    _api.Verify(a => a.GetUploadStatsAsync(SystemHealthViewModel.UploadDayCount, "UTC", It.IsAny<CancellationToken>()), Times.Exactly(2));
    Assert.Equal(5, Assert.Single(_viewModel.UploadDays).Uploads);
    Assert.Equal("split", Assert.Single(_viewModel.StageTimes).Stage);
  }

  [Fact]
  public async Task RefreshAsync_Searches_ReplacesThePointsAndFillsTheTexts()
  {
    SearchGroupTotals two = new(2, 0, 80, 2, 0, 60, 40);
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => HealthTestData.Report(searches: HealthTestData.Searches(busy: (1, two, HealthTestData.NoSearches))));

    await _viewModel.RefreshAsync(ct: Ct);
    await _viewModel.RefreshAsync(ct: Ct);

    Assert.Equal(180, _viewModel.SearchPoints.Count);
    Assert.Equal(12, _viewModel.SearchPoints[^1].SearchesPerMinute);
    Assert.Equal(180, _viewModel.SearchReport?.Buckets.Count);
    Assert.Equal("Last minute: 2 searches · 40 ms average", _viewModel.SearchLastMinuteText);
    Assert.Equal("Last 30 minutes: 2 searches · 40 ms average", _viewModel.SearchWindowText);
    Assert.Equal("Of 40 ms in the API: OpenSearch round trip 30 ms, inside OpenSearch 20 ms", _viewModel.SearchBreakdownText);
    Assert.Equal("Counted by the API on host-a since 12:00.", _viewModel.SearchInstanceText);
    Assert.False(_viewModel.HasSearchReplicaWarning);
  }

  [Theory]
  [InlineData("live", true)]
  [InlineData("silent", false)]
  [InlineData("stopped", false)]
  public async Task RefreshAsync_SecondApiInstance_WarnsOnlyWhenItIsLive(string state, bool warns)
  {
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Report(
      instances: [HealthTestData.Instance("api"), HealthTestData.Instance("api", state, host: "host-b"), HealthTestData.Instance("worker")]));

    await _viewModel.RefreshAsync(ct: Ct);

    Assert.Equal(warns, _viewModel.HasSearchReplicaWarning);
    Assert.Equal(warns ? "2 API instances are running; this shows only the one that answered (host-a)." : null, _viewModel.SearchReplicaWarning);
  }

  [Fact]
  public async Task Clear_AfterSearches_EmptiesThem()
  {
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Report(
      instances: [HealthTestData.Instance("api"), HealthTestData.Instance("api", host: "host-b")]));
    await _viewModel.RefreshAsync(ct: Ct);

    _viewModel.Clear();

    Assert.Empty(_viewModel.SearchPoints);
    Assert.Null(_viewModel.SearchReport);
    Assert.All(
      [_viewModel.SearchLastMinuteText, _viewModel.SearchWindowText, _viewModel.SearchBreakdownText, _viewModel.SearchInstanceText, _viewModel.SearchReplicaWarning],
      Assert.Null);
  }

  [Fact]
  public async Task RefreshAsync_ApiFails_SaysWhyAndKeepsWhatItHad()
  {
    await _viewModel.RefreshAsync(ct: Ct);
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API cannot be reached."));

    await _viewModel.RefreshAsync(ct: Ct);

    Assert.Equal("The API cannot be reached.", _viewModel.Error);
    Assert.Equal(3, _viewModel.Services.Count);
  }

  [Fact]
  public async Task AskRetryCommand_WithoutMaintain_DisabledAndSaysWhy()
  {
    _api.Setup(a => a.GetOutboxAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Outbox(HealthTestData.DeadLetters("a", 2)));
    await _viewModel.RefreshAsync(ct: Ct);

    Assert.False(_viewModel.AskRetryCommand.CanExecute(_viewModel.DeadLetterGroups[0]));
    Assert.Equal(HealthText.NeedsMaintain, _viewModel.RetryToolTip);
  }

  [Fact]
  public async Task ConfirmRetryCommand_Group_RetriesItAndSaysHowMany()
  {
    DeadLetterGroup group = HealthTestData.DeadLetters("Timeout after <n> ms", 2);
    _api.Setup(a => a.GetOutboxAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Outbox(group));
    _api.Setup(a => a.RetryDeadLettersAsync(group.Key, It.IsAny<CancellationToken>())).ReturnsAsync(2);
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);

    _viewModel.AskRetryCommand.Execute(group);
    Assert.Equal("Retry 2 deliveries that failed with this reason?", _viewModel.PendingRetry?.Question);
    await _viewModel.ConfirmRetryCommand.ExecuteAsync(null);

    _api.Verify(a => a.RetryDeadLettersAsync(group.Key, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Null(_viewModel.PendingRetry);
    Assert.Equal("2 deliveries will be tried again.", _viewModel.RetryResult);
  }

  [Fact]
  public async Task CancelRetryCommand_Pending_RetriesNothing()
  {
    _api.Setup(a => a.GetOutboxAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Outbox(HealthTestData.DeadLetters("a", 2)));
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);
    _viewModel.AskRetryCommand.Execute(null);

    _viewModel.CancelRetryCommand.Execute(null);
    await _viewModel.ConfirmRetryCommand.ExecuteAsync(null);

    _api.Verify(a => a.RetryDeadLettersAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task RefreshNowCommand_RightAfterARefresh_LoadsTheSlowPartsToo()
  {
    await _viewModel.RefreshAsync(ct: Ct);

    await _viewModel.RefreshNowCommand.ExecuteAsync(null);

    _api.Verify(a => a.GetHealthAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    _api.Verify(a => a.GetOutboxAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    _api.Verify(a => a.GetUploadStatsAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task RefreshNowCommand_WhileItRuns_IsDisabled()
  {
    TaskCompletionSource<HealthReport> answer = new();
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).Returns(answer.Task);

    Task refresh = _viewModel.RefreshNowCommand.ExecuteAsync(null);
    Assert.False(_viewModel.RefreshNowCommand.CanExecute(null));
    answer.SetResult(HealthTestData.Report());
    await refresh;

    Assert.True(_viewModel.RefreshNowCommand.CanExecute(null));
  }

  [Fact]
  public async Task RefreshAsync_OnlyRunningServices_NothingToRemove()
  {
    await _viewModel.RefreshAsync(ct: Ct);

    Assert.False(_viewModel.HasRemovableServices);
    Assert.All(_viewModel.Services, s => Assert.False(s.CanRemove));
  }

  [Fact]
  public async Task AskRemoveCommand_WithoutMaintain_DisabledAndSaysWhy()
  {
    ListServices(Stopped, Silent);
    await _viewModel.RefreshAsync(ct: Ct);

    Assert.False(_viewModel.AskRemoveCommand.CanExecute(_viewModel.Services[0]));
    Assert.False(_viewModel.AskRemoveAllCommand.CanExecute(null));
    Assert.Equal(HealthText.NeedsMaintain, _viewModel.RemoveToolTip);
  }

  [Theory]
  [InlineData("stopped", "Remove the Worker on host-a from the list?")]
  [InlineData("silent", "Remove the Worker on host-a from the list? It didn't say it was stopping, so it may have crashed.")]
  public async Task AskRemoveCommand_OneRow_NamesItAndWarnsOfACrash(string state, string question)
  {
    ListServices(HealthTestData.Instance("worker", state));
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);

    _viewModel.AskRemoveCommand.Execute(Assert.Single(_viewModel.Services));

    Assert.Equal(["worker-host-a"], _viewModel.PendingRemove?.InstanceIds);
    Assert.Equal(question, _viewModel.PendingRemove?.Question);
  }

  [Fact]
  public async Task AskRemoveCommand_RunningRow_AsksNothing()
  {
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);

    _viewModel.AskRemoveCommand.Execute(_viewModel.Services[0]);
    _viewModel.AskRemoveAllCommand.Execute(null);

    Assert.False(_viewModel.IsConfirmingRemove);
  }

  [Fact]
  public async Task ConfirmRemoveCommand_All_RemovesThoseListedWhenAskedAndRefreshes()
  {
    ListServices(Live, Stopped, Silent);
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);
    _viewModel.AskRemoveAllCommand.Execute(null);
    Assert.Equal("Remove 2 services that aren't running from the list? 1 didn't say it was stopping, so it may have crashed.", _viewModel.PendingRemove?.Question);

    // Another one crashes before the admin confirms: it isn't removed unseen.
    ServiceInstance crashed = HealthTestData.Instance("api", "silent", host: "host-z");
    ListServices(Live, Stopped, Silent, crashed);
    await _viewModel.RefreshAsync(ct: Ct);
    IReadOnlyList<string>? sent = null;
    _api.Setup(a => a.RemoveInstancesAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
      .Callback((IReadOnlyList<string> ids, CancellationToken _) =>
      {
        sent = ids;
        ListServices(Live, crashed);
      })
      .ReturnsAsync(2);
    await _viewModel.ConfirmRemoveCommand.ExecuteAsync(null);

    Assert.Equal([Stopped.InstanceId, Silent.InstanceId], sent?.Order(StringComparer.Ordinal).Reverse());
    Assert.Equal([crashed.InstanceId, Live.InstanceId], _viewModel.Services.Select(s => s.Instance.InstanceId));
    Assert.False(_viewModel.IsConfirmingRemove);
    Assert.Equal("2 services removed.", _viewModel.RemoveResult);
  }

  [Fact]
  public async Task ConfirmRemoveCommand_OneIsRunningAgain_SaysItStayed()
  {
    ListServices(Stopped, Silent);
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);
    _viewModel.AskRemoveAllCommand.Execute(null);
    _api.Setup(a => a.RemoveInstancesAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
      .Callback(() => ListServices(Silent with { State = "live" }))
      .ReturnsAsync(1);

    await _viewModel.ConfirmRemoveCommand.ExecuteAsync(null);

    Assert.Equal("1 service removed. 1 service is running again and stayed.", _viewModel.RemoveResult);
  }

  [Fact]
  public async Task ConfirmRemoveCommand_PollAskedBefore_ItsLateAnswerIsDropped()
  {
    ListServices(Live, Stopped);
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);
    _viewModel.AskRemoveAllCommand.Execute(null);
    TaskCompletionSource<HealthReport> late = new();
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).Returns(late.Task);
    Task poll = _viewModel.RefreshAsync(ct: Ct);
    ListServices(Live);
    _api.Setup(a => a.RemoveInstancesAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);

    await _viewModel.ConfirmRemoveCommand.ExecuteAsync(null);
    late.SetResult(HealthTestData.Report(instances: [Live, Stopped]));
    await poll;

    Assert.Equal([Live.InstanceId], _viewModel.Services.Select(s => s.Instance.InstanceId));
  }

  [Fact]
  public async Task ConfirmRemoveCommand_ApiFails_SaysWhyAndKeepsTheList()
  {
    ListServices(Live, Stopped);
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);
    _viewModel.AskRemoveAllCommand.Execute(null);
    _api.Setup(a => a.RemoveInstancesAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API cannot be reached."));

    await _viewModel.ConfirmRemoveCommand.ExecuteAsync(null);

    Assert.Equal("The API cannot be reached.", _viewModel.RemoveResult);
    Assert.Equal(2, _viewModel.Services.Count);
  }

  [Fact]
  public async Task CancelRemoveCommand_Pending_RemovesNothing()
  {
    ListServices(Stopped);
    _viewModel.CanMaintain = true;
    await _viewModel.RefreshAsync(ct: Ct);
    _viewModel.AskRemoveAllCommand.Execute(null);

    _viewModel.CancelRemoveCommand.Execute(null);
    await _viewModel.ConfirmRemoveCommand.ExecuteAsync(null);

    _api.Verify(a => a.RemoveInstancesAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  private static ServiceInstance Live { get; } = HealthTestData.Instance("worker");

  private static ServiceInstance Stopped { get; } = HealthTestData.Instance("worker", "stopped", host: "host-c");

  private static ServiceInstance Silent { get; } = HealthTestData.Instance("processing", "silent", host: "host-b");

  private void ListServices(params ServiceInstance[] instances) =>
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Report(instances: instances));

  [Fact]
  public async Task RefreshAsync_Report_FillsTheTables()
  {
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Report(waiting: 3, running: 1));

    await _viewModel.RefreshAsync(ct: Ct);

    Assert.Equal(new InfoRow("Split", "3 waiting · 1 running"), Assert.Single(_viewModel.StageRows));
    Assert.Equal("Oldest waiting 3 min", _viewModel.OldestWaitText);
    Assert.Equal(("node-1", "50% used"), (Assert.Single(_viewModel.NodeRows).Label, _viewModel.NodeRows[0].Value));
    Assert.Equal(("Database 1.0 MB", "Disk watermarks: 85% low · 90% high · 95% flood stage"), (_viewModel.DatabaseText, _viewModel.WatermarksText));
    Assert.True(_viewModel.HasNoStuckJobs);
  }

  [Fact]
  public async Task Clear_SignedOut_ForgetsEverything()
  {
    await _viewModel.RefreshAsync(ct: Ct);

    _viewModel.Clear();

    Assert.Empty(_viewModel.Services);
    Assert.Empty(_viewModel.LivePoints);
    Assert.Null(_viewModel.CheckedText);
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