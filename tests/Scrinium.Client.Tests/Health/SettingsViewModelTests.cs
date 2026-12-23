using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Health;

public sealed class SettingsViewModelTests : IDisposable
{
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(HealthTestData.CheckedAt));
  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly SettingsViewModel _viewModel;

  public SettingsViewModelTests()
  {
    _api.Setup(a => a.GetHealthAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Report());
    _api.Setup(a => a.GetOutboxAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Outbox());
    _api.Setup(a => a.GetUploadStatsAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Uploads());
    _api.Setup(a => a.GetStageTimesAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Stages());
    _api.Setup(a => a.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Index());
    _api.Setup(a => a.GetSearchClusterAsync(It.IsAny<CancellationToken>())).ReturnsAsync(HealthTestData.Cluster());
    _viewModel = new SettingsViewModel(new SystemHealthViewModel(_api.Object, _time), new SearchIndexViewModel(_api.Object, _time));
  }

  public void Dispose()
  {
    _viewModel.SystemHealth.Dispose();
    _viewModel.SearchIndex.Dispose();
  }

  [Fact]
  public void IsShown_Shown_OnlyTheSelectedPagePolls()
  {
    _viewModel.IsShown = true;

    Assert.Equal((true, false), (_viewModel.SystemHealth.IsShown, _viewModel.SearchIndex.IsShown));

    _viewModel.SelectCommand.Execute(SettingsPage.SearchIndex);

    Assert.Equal((false, true, true), (_viewModel.SystemHealth.IsShown, _viewModel.SearchIndex.IsShown, _viewModel.IsSearchIndexSelected));
  }

  [Fact]
  public void Select_Hidden_NoPagePolls()
  {
    _viewModel.SelectCommand.Execute(SettingsPage.SearchIndex);

    Assert.Equal((false, false), (_viewModel.SystemHealth.IsShown, _viewModel.SearchIndex.IsShown));
  }

  [Fact]
  public void CanMaintain_Set_PassedToBothPages()
  {
    _viewModel.CanMaintain = true;

    Assert.Equal((true, true), (_viewModel.SystemHealth.CanMaintain, _viewModel.SearchIndex.CanMaintain));
  }

  [Fact]
  public async Task ProblemAction_StartRebuild_OpensSearchIndexWithTheRebuildDialog()
  {
    _viewModel.CanMaintain = true;

    _viewModel.SystemHealth.ActCommand.Execute(new Client.Health.HealthProblemItem(HealthTestData.Problem(action: "start-rebuild"), null));

    for (int i = 0; i < 1000 && !_viewModel.SearchIndex.IsRebuildDialogOpen; i++)
    {
      await Task.Yield();
    }

    Assert.True(_viewModel.IsSearchIndexSelected);
    Assert.True(_viewModel.SearchIndex.IsRebuildDialogOpen);
  }

  [Theory]
  [InlineData("open-processing", UploadListFilter.Failed)]
  public void ProblemAction_OpenProcessing_AsksForTheFailedTab(string action, UploadListFilter expected)
  {
    List<UploadListFilter> asked = [];
    _viewModel.ProcessingRequested += (_, filter) => asked.Add(filter);

    _viewModel.SystemHealth.ActCommand.Execute(new Client.Health.HealthProblemItem(HealthTestData.Problem(action: action), null));

    Assert.Equal([expected], asked);
  }

  [Fact]
  public void OpenStuckJob_Asked_AsksForTheInProgressTab()
  {
    List<UploadListFilter> asked = [];
    _viewModel.ProcessingRequested += (_, filter) => asked.Add(filter);

    _viewModel.SystemHealth.OpenStuckJobCommand.Execute(null);

    Assert.Equal([UploadListFilter.InProgress], asked);
  }

  [Fact]
  public void ProblemAction_OpenServices_AsksTheViewToScroll()
  {
    int asked = 0;
    _viewModel.ServicesRequested += (_, _) => asked++;

    _viewModel.SystemHealth.ActCommand.Execute(new Client.Health.HealthProblemItem(HealthTestData.Problem(action: "open-services"), null));

    Assert.Equal(1, asked);
  }

  [Fact]
  public void Clear_SignedOut_StopsAndGoesBackToSystemStatus()
  {
    _viewModel.IsShown = true;
    _viewModel.SelectCommand.Execute(SettingsPage.SearchIndex);

    _viewModel.Clear();

    Assert.Equal((false, false, true), (_viewModel.IsShown, _viewModel.SearchIndex.IsShown, _viewModel.IsSystemStatusSelected));
  }
}