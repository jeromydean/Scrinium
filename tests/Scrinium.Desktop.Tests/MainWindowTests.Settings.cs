using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LiveChartsCore.SkiaSharpView.Avalonia;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// ADMIN-1 and CHART-1: the Settings area behind the rail's Admin, the System status and Search index pages, and the
// status bar's problems badge.
public sealed partial class MainWindowTests
{
  private static readonly DateTime HealthCheckedAt = new(2026, 12, 23, 14, 0, 0, DateTimeKind.Utc);

  [AvaloniaFact]
  public async Task RailAdmin_WithoutSystemHealth_IsHidden()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi();
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Profile is not null);

      Assert.False(Find<Button>(window, "RailSettings").IsEffectivelyVisible);
      Assert.DoesNotContain(Find<Control>(window, "RailArea").GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "Admin");
      Assert.False(Find<Control>(window, "HealthBadgeButton").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RailSettings_SystemHealth_OpensSystemStatusWithTheProblemsAndCharts()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([new HealthProblem("no-instance", "critical", "No Worker is running", "Search stops updating. Start the Worker.", "open-services", HealthCheckedAt.AddMinutes(-20))]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.CanUseAdmin);
      Assert.True(Find<Button>(window, "RailSettings").IsEffectivelyEnabled);

      Click(window, Find<Button>(window, "RailSettings"));
      await WaitForAsync(() => Find<ItemsControl>(window, "ProblemList").ItemCount == 1);

      Assert.True(Find<Control>(window, "SettingsArea").IsVisible);
      Assert.False(Find<Control>(window, "DocumentDock").IsVisible);
      Assert.Contains("active", Find<Button>(window, "RailSettings").Classes);
      Assert.Contains("selected", Find<Button>(window, "NavSystemStatus").Classes);
      Assert.False(Find<Control>(window, "AllFinePanel").IsVisible);
      Assert.Contains("No Worker is running", TextsIn(Find<ItemsControl>(window, "ProblemList")));
      Assert.Contains("since 13:40", TextsIn(Find<ItemsControl>(window, "ProblemList")));
      Assert.Equal(3, Find<ItemsControl>(window, "ServiceRows").ItemCount);
      Assert.NotEmpty(Find<CartesianChart>(window, "LiveChart").Series);
      Assert.NotEmpty(Find<CartesianChart>(window, "UploadsChart").Series);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatus_NoProblems_SaysEverythingLooksFine()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => Find<Control>(window, "AllFinePanel").IsVisible);

      Assert.Equal("Everything looks fine", Find<TextBlock>(window, "AllFineText").Text);
      Assert.Equal("Last checked 14:00:00", Find<TextBlock>(window, "CheckedText").Text);
      Assert.Equal(0, Find<ItemsControl>(window, "ProblemList").ItemCount);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatus_ProblemButtonClicked_OpensTheSearchIndexPage()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([new HealthProblem("index-behind", "warning", "Search is behind", "New documents take long to show.", "open-search-index", null)]));
    AnswerSearchIndex(apiClient, null);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => Find<ItemsControl>(window, "ProblemList").ItemCount == 1);
      Button action = Find<ItemsControl>(window, "ProblemList").GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("problemAction"));
      Assert.Equal("Open Search index", action.Content);

      Click(window, action);
      await WaitForAsync(() => Find<Control>(window, "SearchIndexPage").IsVisible);

      Assert.False(Find<Control>(window, "SystemStatusPage").IsVisible);
      Assert.Contains("selected", Find<Button>(window, "NavSearchIndex").Classes);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("NavUsersAndGroups", "Users and groups", "UI-22")]
  [InlineData("NavRoles", "Roles and permissions", "UI-22")]
  [InlineData("NavFields", "Fields", "FIELD-1")]
  [InlineData("NavAccessRules", "Access rules", "SEC-5")]
  [InlineData("NavRetention", "Retention and legal hold", "RET-1")]
  [InlineData("NavImportSources", "Import sources", "IMPORT-1")]
  [InlineData("NavWorkflows", "Workflows", "LATER-2")]
  [InlineData("NavAuditLog", "Audit log", "AUDIT-2")]
  public async Task SettingsNav_NotBuiltYet_IsDisabledAndNamesItsPlanItem(string name, string label, string planId)
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      Button entry = Find<Button>(window, name);

      Assert.False(entry.IsEffectivelyEnabled);
      Assert.StartsWith($"Coming soon: {label} ({planId})\n", ToolTip.GetTip(entry) as string, StringComparison.Ordinal);
      Assert.Equal(label + ", coming soon", AutomationProperties.GetName(entry));
      Assert.Contains(label, TextsIn(entry));

      Click(window, entry);
      Assert.True(Find<Control>(window, "SystemStatusPage").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatus_WithoutMaintain_RetryButtonsDisabledAndSayWhy()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([]), new DeadLetterGroup("Timeout after <n> ms", "Timeout after 300 ms", 4, HealthCheckedAt.AddHours(-1), HealthCheckedAt.AddMinutes(-3), ["sheet.indexed"]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => Find<ItemsControl>(window, "DeadLetterRowList").ItemCount == 1);

      Button retry = Find<ItemsControl>(window, "DeadLetterRowList").GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("deadLetterRetry"));
      Button retryAll = Find<Button>(window, "RetryAllButton");
      Assert.False(retry.IsEffectivelyEnabled);
      Assert.False(retryAll.IsEffectivelyEnabled);
      Assert.Equal(Client.Health.HealthText.NeedsMaintain, ToolTip.GetTip(retryAll));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatus_RetryClickedAndConfirmed_RetriesTheGroup()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth, UserProfile.SystemMaintain);
    DeadLetterGroup group = new("Timeout after <n> ms", "Timeout after 300 ms", 4, HealthCheckedAt.AddHours(-1), HealthCheckedAt.AddMinutes(-3), ["sheet.indexed"]);
    AnswerHealth(apiClient, HealthReportOf([]), group);
    apiClient.Setup(c => c.RetryDeadLettersAsync(group.Key, It.IsAny<CancellationToken>())).ReturnsAsync(4);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => Find<ItemsControl>(window, "DeadLetterRowList").ItemCount == 1);
      Button retry = Find<ItemsControl>(window, "DeadLetterRowList").GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("deadLetterRetry"));

      retry.BringIntoView();
      Dispatcher.UIThread.RunJobs();
      Click(window, retry);
      Assert.True(Find<Control>(window, "RetryConfirm").IsVisible);
      Assert.Equal("Retry 4 deliveries that failed with this reason?", Find<TextBlock>(window, "RetryQuestion").Text);
      Find<Control>(window, "RetryConfirm").BringIntoView();
      Dispatcher.UIThread.RunJobs();
      Click(window, Find<Button>(window, "ConfirmRetryButton"));
      await WaitForAsync(() => Find<TextBlock>(window, "RetryResultText").IsVisible);

      apiClient.Verify(c => c.RetryDeadLettersAsync(group.Key, It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal("4 deliveries will be tried again.", Find<TextBlock>(window, "RetryResultText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatus_RemoveClickedAndConfirmed_RemovesTheStoppedServiceOnly()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth, UserProfile.SystemMaintain);
    HealthReport running = HealthReportOf([]);
    ServiceInstance stopped = running.Instances[1] with { InstanceId = "worker-old", Host = "app-0", State = "stopped" };
    AnswerHealth(apiClient, running with { Instances = [.. running.Instances, stopped] });
    apiClient.Setup(c => c.RemoveInstancesAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
      .Callback(() => AnswerHealth(apiClient, running))
      .ReturnsAsync(1);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => Find<ItemsControl>(window, "ServiceRows").ItemCount == 4);
      Button remove = Assert.Single(ServiceRemoveButtons(window), b => b.IsEffectivelyVisible);
      Assert.True(Find<Button>(window, "RemoveAllServicesButton").IsVisible);

      remove.BringIntoView();
      Dispatcher.UIThread.RunJobs();
      Click(window, remove);
      Assert.Equal("Remove the Worker on app-0 from the list?", Find<TextBlock>(window, "RemoveQuestion").Text);
      Find<Control>(window, "RemoveConfirm").BringIntoView();
      Dispatcher.UIThread.RunJobs();
      ViewCapture.SavePng(window, "system-status-remove-service");
      Click(window, Find<Button>(window, "ConfirmRemoveButton"));
      await WaitForAsync(() => Find<TextBlock>(window, "RemoveResultText").IsVisible);

      apiClient.Verify(c => c.RemoveInstancesAsync(It.Is<IReadOnlyList<string>>(ids => ids.Single() == "worker-old"), It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal("1 service removed.", Find<TextBlock>(window, "RemoveResultText").Text);
      Assert.Equal(3, Find<ItemsControl>(window, "ServiceRows").ItemCount);
      Assert.False(Find<Control>(window, "RemoveConfirm").IsVisible);
      Assert.False(Find<Button>(window, "RemoveAllServicesButton").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatus_WithoutMaintain_RemoveButtonsDisabledAndRefreshWorks()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    HealthReport running = HealthReportOf([]);
    AnswerHealth(apiClient, running with { Instances = [running.Instances[0], running.Instances[1] with { State = "silent" }] });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => Find<ItemsControl>(window, "ServiceRows").ItemCount == 2);

      Button removeAll = Find<Button>(window, "RemoveAllServicesButton");
      Assert.False(removeAll.IsEffectivelyEnabled);
      Assert.False(Assert.Single(ServiceRemoveButtons(window), b => b.IsEffectivelyVisible).IsEffectivelyEnabled);
      Assert.Equal(Client.Health.HealthText.NeedsMaintain, ToolTip.GetTip(removeAll));

      AnswerHealth(apiClient, running);
      Click(window, Find<Button>(window, "RefreshStatusButton"));
      await WaitForAsync(() => Find<ItemsControl>(window, "ServiceRows").ItemCount == 3);
    }
    finally
    {
      window.Close();
    }
  }

  private static IEnumerable<Button> ServiceRemoveButtons(MainWindow window) =>
    Find<ItemsControl>(window, "ServiceRows").GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("removeService"));

  [AvaloniaFact]
  public async Task HealthBadge_CriticalProblem_RedAndOpensSystemStatus()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    apiClient.Setup(c => c.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HealthSummary(HealthCheckedAt, 1, 1));
    AnswerHealth(apiClient, HealthReportOf([]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => Find<Control>(window, "HealthBadgeButton").IsVisible);

      Assert.Equal("2 problems", Find<TextBlock>(window, "HealthBadgeText").Text);
      Assert.Contains("critical", Find<Border>(window, "HealthBadge").Classes);

      Click(window, Find<Button>(window, "HealthBadgeButton"));

      Assert.True(Find<Control>(window, "SettingsArea").IsVisible);
      Assert.True(Find<Control>(window, "SystemStatusPage").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchIndex_RebuildClicked_OpensTheDialogWithTheLiveSettingsAndStarts()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth, UserProfile.SystemMaintain);
    AnswerHealth(apiClient, HealthReportOf([]));
    AnswerSearchIndex(apiClient, null);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      Click(window, Find<Button>(window, "NavSearchIndex"));
      await WaitForAsync(() => Find<TextBlock>(window, "IndexNameText").Text == "scrinium → scrinium-1");

      Assert.Equal("1,204 pages of 1,204 in the database", Find<TextBlock>(window, "SheetsText").Text);
      Assert.Equal("Up to date", Find<TextBlock>(window, "MappingText").Text);
      Click(window, Find<Button>(window, "OpenRebuildButton"));

      Assert.True(Find<Control>(window, "RebuildDialog").IsVisible);
      Assert.Equal((2m, 1m), (Find<NumericUpDown>(window, "RebuildShardsInput").Value, Find<NumericUpDown>(window, "RebuildReplicasInput").Value));
      Assert.Equal("It writes 310 documents with 1,204 pages.", Find<TextBlock>(window, "RebuildWillWriteText").Text);

      Click(window, Find<Button>(window, "StartRebuildButton"));
      await WaitForAsync(() => !Find<Control>(window, "RebuildDialog").IsVisible);

      apiClient.Verify(c => c.StartSearchIndexRebuildAsync(2, 1, It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchIndex_WithoutMaintain_ActionsDisabled()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([]));
    AnswerSearchIndex(apiClient, null);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      Click(window, Find<Button>(window, "NavSearchIndex"));
      await WaitForAsync(() => Find<TextBlock>(window, "IndexNameText").Text?.Length > 0);

      Assert.False(Find<Button>(window, "OpenRebuildButton").IsEffectivelyEnabled);
      Assert.False(Find<Button>(window, "ApplySettingsButton").IsEffectivelyEnabled);
      Assert.False(Find<NumericUpDown>(window, "ReplicasInput").IsEffectivelyEnabled);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatusAndSearchIndex_Shown_SaveLightAndDarkScreenshots()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth, UserProfile.SystemMaintain);
    apiClient.Setup(c => c.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HealthSummary(HealthCheckedAt, 1, 1));
    AnswerHealth(
      apiClient,
      HealthReportOf([
        new HealthProblem("instance-silent", "critical", "A processing worker stopped answering", "Uploads it held wait until their lease runs out. Check the host.", "open-services", HealthCheckedAt.AddMinutes(-12)),
        new HealthProblem("dead-letters", "warning", "4 changes were not delivered to the search index", "Search may miss them. Retry them after fixing the cause.", "retry-dead-letters", HealthCheckedAt.AddHours(-1)),
      ]),
      new DeadLetterGroup("Timeout after <n> ms", "Timeout after 300 ms", 4, HealthCheckedAt.AddHours(-1), HealthCheckedAt.AddMinutes(-3), ["sheet.indexed"]));
    AnswerSearchIndex(apiClient, new SearchIndexRebuild(Guid.NewGuid(), "building", "scrinium-2", 2, 1, Guid.NewGuid(), "Admin", HealthCheckedAt.AddMinutes(-3), HealthCheckedAt.AddMinutes(-3), null, 800, 1204, 95, null, false));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    window.Width = 1440;
    window.Height = 1000;
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => Find<ItemsControl>(window, "ProblemList").ItemCount == 2 && Find<ItemsControl>(window, "DeadLetterRowList").ItemCount == 1);

      string statusLight = ViewCapture.SavePng(window, "settings-system-status-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string statusDark = ViewCapture.SavePng(window, "settings-system-status-dark");

      Click(window, Find<Button>(window, "NavSearchIndex"));
      await WaitForAsync(() => Find<Control>(window, "RebuildProgressCard").IsVisible);
      string indexDark = ViewCapture.SavePng(window, "settings-search-index-dark");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
      Dispatcher.UIThread.RunJobs();
      string indexLight = ViewCapture.SavePng(window, "settings-search-index-light");

      Assert.All([statusLight, statusDark, indexDark, indexLight], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatus_Searches_ShowsTheCardWithBothChartsAndSavesScreenshots()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    window.Width = 1440;
    window.Height = 1000;
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => viewModel.Settings.SystemHealth.SearchPoints.Count > 0);
      Control card = Find<Control>(window, "SearchesCard");
      card.BringIntoView();
      Dispatcher.UIThread.RunJobs();

      Assert.True(card.IsEffectivelyVisible);
      Assert.Equal(["Searches", "Filter counts", "Failed"], SeriesNames(window, "SearchCountChart"));
      Assert.Equal(["API request", "OpenSearch round trip", "Inside OpenSearch", "Filter counts"], SeriesNames(window, "SearchTimeChart"));
      Assert.All(
        Find<CartesianChart>(window, "SearchCountChart").Series.Concat(Find<CartesianChart>(window, "SearchTimeChart").Series),
        s => Assert.Equal(180, s.Values?.Cast<object>().Count()));
      Assert.StartsWith("Last 30 minutes: ", Find<TextBlock>(window, "SearchWindowText").Text, StringComparison.Ordinal);
      Assert.EndsWith(" · 1 failed", Find<TextBlock>(window, "SearchWindowText").Text, StringComparison.Ordinal);
      Assert.StartsWith("Last minute: ", Find<TextBlock>(window, "SearchLastMinuteText").Text, StringComparison.Ordinal);
      Assert.StartsWith("Of ", Find<TextBlock>(window, "SearchBreakdownText").Text, StringComparison.Ordinal);
      Assert.Equal("Counted by the API on app-1 since 11:00.", Find<TextBlock>(window, "SearchInstanceText").Text);
      Assert.False(Find<Control>(window, "SearchReplicaWarning").IsVisible);
      Assert.Equal("Searches per minute, last 30 minutes", AutomationProperties.GetName(Find<CartesianChart>(window, "SearchCountChart")));
      Assert.Equal("Average search time, last 30 minutes", AutomationProperties.GetName(Find<CartesianChart>(window, "SearchTimeChart")));

      string light = ViewCapture.SavePng(window, "settings-searches-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "settings-searches-dark");
      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SystemStatus_TwoLiveApiInstances_WarnsThatOnlyOneIsShown()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    HealthReport report = HealthReportOf([]);
    AnswerHealth(apiClient, report with { Instances = [.. report.Instances, report.Instances[0] with { InstanceId = "api-app-2", Host = "app-2" }] });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);
      await WaitForAsync(() => Find<Control>(window, "SearchReplicaWarning").IsVisible);

      Assert.Equal("2 API instances are running; this shows only the one that answered (app-1).", Find<TextBlock>(window, "SearchReplicaWarningText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  private static IEnumerable<string?> SeriesNames(MainWindow window, string chart) => Find<CartesianChart>(window, chart).Series.Select(s => s.Name);

  // A wave of searches over 30 minutes with a quiet spell and one failure.
  private static SearchActivityReport SearchesOf()
  {
    static SearchGroupTotals Totals(long count, long failed, double ms) => new(count, failed, count * ms, count, failed, count * ms * 0.7, count * ms * 0.5);
    return new SearchActivityReport("api-app-1", "app-1", HealthCheckedAt.AddHours(-3), 10, Enumerable.Range(0, 180)
      .Select(i =>
      {
        long count = i is > 80 and < 100 ? 0 : (long)Math.Round(8 + (6 * Math.Sin(i / 9.0)));
        double ms = 45 + (15 * Math.Cos(i / 7.0));
        return new SearchActivityBucket(HealthCheckedAt.AddSeconds(-10 * (180 - i)), Totals(count, i == 120 ? 1 : 0, ms), Totals(count, 0, ms * 1.4));
      })
      .ToList());
  }

  private static FakeTimeProvider SettingsClock() => new(new DateTimeOffset(HealthCheckedAt));

  private static async Task OpenSettingsAsync(MainWindow window, MainWindowViewModel viewModel)
  {
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitForAsync(() => viewModel.CanUseAdmin);
    Click(window, Find<Button>(window, "RailSettings"));
    await WaitForAsync(() => Find<Control>(window, "SystemStatusPage").IsVisible);
  }

  // A caller with these permissions and an empty search.
  private static Mock<IScriniumApiClient> AdminApi(params string[] permissions)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UserProfile(Guid.NewGuid(), "admin", permissions, null, null, [], [], new DateTimeOffset(HealthCheckedAt)));
    apiClient.Setup(c => c.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HealthSummary(HealthCheckedAt, 0, 0));
    return apiClient;
  }

  private static void AnswerHealth(Mock<IScriniumApiClient> apiClient, HealthReport report, params DeadLetterGroup[] deadLetters)
  {
    apiClient.Setup(c => c.GetHealthAsync(It.IsAny<CancellationToken>())).ReturnsAsync(report);
    apiClient.Setup(c => c.GetOutboxAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new OutboxReport(report.Outbox, deadLetters));
    apiClient.Setup(c => c.GetUploadStatsAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStats(
      new DateOnly(2026, 12, 10),
      new DateOnly(2026, 12, 23),
      Enumerable.Range(0, 14).Select(i => new UploadDayStats(new DateOnly(2026, 12, 10).AddDays(i), 10 + i, 8 + i, i % 3, 2)).ToList()));
    apiClient.Setup(c => c.GetStageTimesAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new StageTimes(
      new DateOnly(2026, 12, 17),
      new DateOnly(2026, 12, 23),
      [new StageTimeStats("convert", 4.2, 18, 40), new StageTimeStats("split", 0.8, 2.5, 120), new StageTimeStats("ocr", 12, 45, 60), new StageTimeStats("attach", 0.3, 1.1, 120)]));
  }

  private static void AnswerSearchIndex(Mock<IScriniumApiClient> apiClient, SearchIndexRebuild? active)
  {
    SearchIndexRebuild done = new(Guid.NewGuid(), "done", "scrinium-1", 2, 1, Guid.NewGuid(), "Admin", HealthCheckedAt.AddDays(-1), HealthCheckedAt.AddDays(-1), HealthCheckedAt.AddDays(-1).AddMinutes(4), 1204, 1204, 5, null, false);
    apiClient.Setup(c => c.GetSearchIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SearchIndexReport(
      "scrinium", "scrinium-1", HealthCheckedAt.AddDays(-1), 1204, 310, 1204, 310, 6 * 1024 * 1024, 2, 1, "1s", "up-to-date", null, active, [done]));
    apiClient.Setup(c => c.GetSearchClusterAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SearchClusterReport(
      "dev",
      "yellow",
      1,
      [new SearchNodeInfo("node-1", ["data", "cluster_manager"], 38, 40L * 1024 * 1024 * 1024, 60L * 1024 * 1024 * 1024)],
      [new SearchShardInfo("scrinium-1", 0, true, "STARTED", "node-1", null), new SearchShardInfo("scrinium-1", 0, false, "UNASSIGNED", null, "No other data node can hold a copy of this shard.")]));
    apiClient.Setup(c => c.StartSearchIndexRebuildAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(done);
  }

  private static HealthReport HealthReportOf(IReadOnlyList<HealthProblem> problems)
  {
    DependencyCheck postgres = new("PostgreSQL", "healthy", 3, "PostgreSQL answered in 3 ms.", new Dictionary<string, long>());
    DependencyCheck search = new("OpenSearch", "degraded", 420, "OpenSearch answered slowly.", new Dictionary<string, long> { ["ms"] = 420 });
    ServiceInstance Instance(string service, string host, string state) =>
      new(service + "-" + host, service, host, "1.4.0", HealthCheckedAt.AddHours(-3), HealthCheckedAt.AddSeconds(-4), HealthCheckedAt.AddSeconds(-4), null, state, "20261223_Health", service == "processing" ? "OCR of 2 pages" : null, [postgres, search]);
    return new HealthReport(
      HealthCheckedAt,
      [postgres, search],
      [Instance("api", "app-1", "live"), Instance("worker", "app-1", "live"), Instance("processing", "proc-2", problems.Any(p => p.Code == "instance-silent") ? "silent" : "live")],
      problems,
      "20261223_Health",
      [new OutboxConsumer("search-indexer", 12, 4, HealthCheckedAt.AddMinutes(-2), 340)],
      new ProcessingBacklog(
        [new StageBacklog("convert", 1, 0, 0), new StageBacklog("split", 3, 1, 1), new StageBacklog("extract", 0, 0, 0), new StageBacklog("ocr", 2, 2, 0), new StageBacklog("attach", 0, 0, 0)],
        6,
        3,
        1,
        HealthCheckedAt.AddMinutes(-4),
        [new InstanceJobs("proc-2", 3)],
        [new StuckJob(Guid.NewGuid(), "ocr", 2, null, 1, HealthCheckedAt.AddMinutes(-25))],
        [new FailureGroup("convert", "ConversionException: The file is password protected", 3, HealthCheckedAt.AddDays(-2), HealthCheckedAt.AddHours(-5))],
        42,
        3),
      new CapacityReport([new NodeDisk("node-1", 40L * 1024 * 1024 * 1024, 60L * 1024 * 1024 * 1024, 40, "fine")], "85%", "90%", "95%", 512L * 1024 * 1024, [new TableSize("PageTexts", 300L * 1024 * 1024), new TableSize("Sheets", 80L * 1024 * 1024)]),
      SearchesOf());
  }
}