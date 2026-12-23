using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Health;

public sealed class SearchIndexViewModelTests : IDisposable
{
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(HealthTestData.CheckedAt));
  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly SearchIndexViewModel _viewModel;

  public SearchIndexViewModelTests()
  {
    _time.SetLocalTimeZone(TimeZoneInfo.Utc);
    _api.Setup(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Index());
    _api.Setup(a => a.GetSearchClusterAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Cluster());
    _viewModel = new SearchIndexViewModel(_api.Object, _time) { CanMaintain = true };
  }

  public void Dispose() => _viewModel.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task RefreshAsync_Index_ShowsItsFactsAndSettings()
  {
    await _viewModel.RefreshAsync(Ct);

    Assert.Equal("scrinium → scrinium-1", _viewModel.IndexText);
    Assert.Equal("1,200 pages of 1,204 in the database", _viewModel.SheetsText);
    Assert.Equal("300 documents of 310 in the database", _viewModel.BundlesText);
    Assert.Equal(("Up to date", "2 shards (changes with a rebuild)"), (_viewModel.MappingText, _viewModel.ShardsText));
    Assert.Equal((1, "1s"), (_viewModel.EditReplicas, _viewModel.EditRefreshInterval));
    Assert.Equal("yellow · 1 data node", _viewModel.ClusterText);
    Assert.Equal(["Shard 0 primary on node-1", "Shard 0 replica not placed: No other node can hold a copy."], _viewModel.Shards);
  }

  [Fact]
  public async Task RefreshAsync_MappingOutOfDate_SaysRebuildNeededAndWhy()
  {
    _api.Setup(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Index(mapping: "out-of-date"));

    await _viewModel.RefreshAsync(Ct);

    Assert.Equal(("Rebuild needed", true, "The text field changed type."), (_viewModel.MappingText, _viewModel.IsMappingOutOfDate, _viewModel.MappingProblem));
  }

  [Fact]
  public async Task OpenRebuildDialogCommand_Defaults_TheLiveIndexsShardsAndReplicasAndWhatItWrites()
  {
    await _viewModel.RefreshAsync(Ct);

    _viewModel.OpenRebuildDialogCommand.Execute(null);

    Assert.True(_viewModel.IsRebuildDialogOpen);
    Assert.Equal((2, 1), (_viewModel.RebuildShards, _viewModel.RebuildReplicas));
    Assert.Equal("It writes 310 documents with 1,204 pages.", _viewModel.RebuildWillWriteText);
  }

  [Fact]
  public async Task StartRebuildCommand_Dialog_StartsWithItsValuesAndCloses()
  {
    await _viewModel.RefreshAsync(Ct);
    _viewModel.OpenRebuildDialogCommand.Execute(null);
    _viewModel.RebuildShards = 3;
    _viewModel.RebuildReplicas = 0;

    await _viewModel.StartRebuildCommand.ExecuteAsync(null);

    _api.Verify(a => a.StartSearchIndexRebuildAsync(3, 0, It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(_viewModel.IsRebuildDialogOpen);
  }

  [Fact]
  public async Task RefreshAsync_RebuildRunning_ShowsProgressAndDisablesStartingAnother()
  {
    _api.Setup(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Index(HealthTestData.Rebuild(done: 50, total: 200)));

    await _viewModel.RefreshAsync(Ct);

    Assert.True(_viewModel.IsRebuilding);
    Assert.Equal(("Copying", 25d, "50 of 200 pages · 12 pages/s"), (_viewModel.RebuildStateText, _viewModel.RebuildPercent, _viewModel.RebuildProgressText));
    Assert.False(_viewModel.OpenRebuildDialogCommand.CanExecute(null));
  }

  [Fact]
  public async Task ConfirmCancelRebuildCommand_AfterAsking_CancelsTheRunningRebuild()
  {
    SearchIndexRebuild running = HealthTestData.Rebuild();
    _api.Setup(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Index(running));
    await _viewModel.RefreshAsync(Ct);

    _viewModel.AskCancelRebuildCommand.Execute(null);
    Assert.True(_viewModel.IsConfirmingCancel);
    await _viewModel.ConfirmCancelRebuildCommand.ExecuteAsync(null);

    _api.Verify(a => a.CancelSearchIndexRebuildAsync(running.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(_viewModel.IsConfirmingCancel);
  }

  [Fact]
  public async Task KeepRebuildCommand_AfterAsking_CancelsNothing()
  {
    _api.Setup(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Index(HealthTestData.Rebuild()));
    await _viewModel.RefreshAsync(Ct);
    _viewModel.AskCancelRebuildCommand.Execute(null);

    _viewModel.KeepRebuildCommand.Execute(null);

    Assert.False(_viewModel.IsConfirmingCancel);
    _api.Verify(a => a.CancelSearchIndexRebuildAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ConfirmApplySettingsCommand_Typed_AppliesThemAndReportsTheWarning()
  {
    _api.Setup(a => a.ChangeSearchIndexSettingsAsync(2, "5s", It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchIndexSettingsResult("scrinium-1", 2, "5s", "The index will stay yellow."));
    await _viewModel.RefreshAsync(Ct);
    _viewModel.EditReplicas = 2;
    _viewModel.EditRefreshInterval = " 5s ";

    _viewModel.AskApplySettingsCommand.Execute(null);
    await _viewModel.ConfirmApplySettingsCommand.ExecuteAsync(null);

    _api.Verify(a => a.ChangeSearchIndexSettingsAsync(2, "5s", It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("The index will stay yellow.", _viewModel.SettingsResult);
  }

  [Fact]
  public async Task RefreshAsync_SettingsBeingEdited_KeepsWhatWasTyped()
  {
    await _viewModel.RefreshAsync(Ct);
    _viewModel.EditReplicas = 3;

    await _viewModel.RefreshAsync(Ct);

    Assert.Equal(3, _viewModel.EditReplicas);
  }

  [Fact]
  public async Task ReplicaHint_MoreThanTheNodesCanHold_Hints()
  {
    await _viewModel.RefreshAsync(Ct);

    _viewModel.EditReplicas = 1;

    Assert.NotNull(_viewModel.ReplicaHint);
  }

  [Fact]
  public async Task Commands_WithoutMaintain_DisabledAndSayWhy()
  {
    _api.Setup(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Index(HealthTestData.Rebuild()));
    _viewModel.CanMaintain = false;
    await _viewModel.RefreshAsync(Ct);

    Assert.False(_viewModel.AskApplySettingsCommand.CanExecute(null));
    Assert.False(_viewModel.AskCancelRebuildCommand.CanExecute(null));
    Assert.False(_viewModel.OpenRebuildDialogCommand.CanExecute(null));
    Assert.Equal(HealthText.NeedsMaintain, _viewModel.ActionToolTip);
  }

  [Fact]
  public async Task RefreshAsync_RecentRebuilds_ListsThem()
  {
    _api.Setup(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Index(recent: [HealthTestData.Rebuild("done", 200, 200)]));

    await _viewModel.RefreshAsync(Ct);

    RebuildRowItem row = Assert.Single(_viewModel.RecentRebuilds);
    Assert.Equal(("Admin One", "Done"), (row.Who, row.ResultText));
  }

  [Fact]
  public async Task RefreshAsync_ClusterDown_ShowsTheIndexWithoutIt()
  {
    _api.Setup(a => a.GetSearchClusterAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("OpenSearch didn't answer.", System.Net.HttpStatusCode.ServiceUnavailable));

    await _viewModel.RefreshAsync(Ct);

    Assert.True(_viewModel.HasReport);
    Assert.False(_viewModel.HasCluster);
    Assert.Empty(_viewModel.Nodes);
  }

  [Fact]
  public async Task IsShown_Hidden_StopsRefreshing()
  {
    _viewModel.IsShown = true;
    _viewModel.IsShown = false;

    _time.Advance(SearchIndexViewModel.PollInterval * 3);
    await Task.Yield();

    _api.Verify(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>()), Times.Once);
  }
}