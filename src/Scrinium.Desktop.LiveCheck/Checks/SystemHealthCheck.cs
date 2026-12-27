using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LiveChartsCore.SkiaSharpView.Avalonia;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// ADMIN-1 and CHART-1: the window's user (no <c>system.health</c>) has no Admin on the rail. A second
/// window signed in as the dev admin uploads a document, opens Settings → System status (every service
/// answering with healthy checks, the charts drawn, no missing service), then Search index: it starts a
/// rebuild with the dialog's defaults, finds the document while the rebuild runs, waits for it to finish
/// and checks that the alias moved to a new index that still finds the document and holds every page.
/// ADMIN-7: Refresh loads the page again, and a process that isn't running, if there is one, can be removed.
/// </summary>
public sealed class SystemHealthCheck : ILiveCheck
{
  // A rebuild of the dev stack's few documents takes seconds; the Worker polls for it.
  private static readonly TimeSpan RebuildWait = TimeSpan.FromMinutes(3);

  // Two heartbeats: a service reports its checks with each one.
  private static readonly TimeSpan HeartbeatWait = TimeSpan.FromSeconds(70);

  private static readonly string[] Services = ["api", "worker", "processing"];

  public string Name => "system-health";

  public string Description => "a user has no Admin on the rail; the admin sees every service healthy, the charts, and rebuilds the search index without losing search";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");

    await session.WaitForAsync(() => session.ViewModel.Profile is not null, "the user's profile", ct);
    LiveSession.Expect(!session.ViewModel.CanUseAdmin, "The window's user lacks system.health (run the check as 'user', the default).");
    LiveSession.Expect(!session.Find<Button>("RailSettings").IsEffectivelyVisible, "The user's rail has no Admin entry.");

    MainWindowViewModel adminViewModel = witness.ViewModel;
    MainWindow adminWindow = new() { DataContext = adminViewModel, Width = 1440, Height = 900 };
    // WebView2 can't run headless (as in the main window).
    adminWindow.PageWebViewFactory = () => null;
    adminWindow.Show();
    try
    {
      await adminViewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(adminViewModel.IsSignedIn, "The admin window signed in: " + adminViewModel.SignInError);
      string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
      LiveUpload upload = await LiveUpload.CreateAsync(witness.ApiClient, runId, TimeProvider.System, ct);
      LiveSession admin = session.For(adminWindow, adminViewModel, witness.ApiClient, upload);
      admin.Note($"Admin: {witness.UserName}; uploaded document {upload.DocumentNumber}.");
      await admin.WaitForAsync(() => adminViewModel.CanUseAdmin, "the admin's profile with system.health", ct);

      await SystemStatusAsync(admin, ct);
      await SearchIndexAsync(admin, upload, ct);
    }
    finally
    {
      adminViewModel.Settings.IsShown = false;
      adminWindow.Close();
    }
  }

  private static async Task SystemStatusAsync(LiveSession admin, CancellationToken ct)
  {
    admin.Click(admin.Find<Button>("RailSettings"));
    SystemHealthViewModel health = admin.ViewModel.Settings.SystemHealth;
    await admin.WaitForAsync(
      () => health.CheckedText is { Length: > 0 } && Services.All(s => health.Services.Any(r => r.Instance.Service == s && r.IsLive)) && health.HasStageTimes,
      "System status with a live API, Worker and processing worker",
      ct);
    LiveSession.Expect(admin.Find<Control>("SystemStatusPage").IsEffectivelyVisible, "Settings opens on System status.");
    LiveSession.Expect(health.Error is null, "System status loaded without an error: " + health.Error);

    // A service that just started reports checks it hasn't run yet as degraded until its next heartbeat (30 s).
    await WaitLongAsync(() => health.Services.Where(r => r.IsLive).All(r => r.Checks.Count > 0 && r.Checks.All(c => c.IsHealthy)), "every live service's checks to turn healthy", ct, HeartbeatWait);
    foreach (ServiceRowItem row in health.Services.Where(r => r.IsLive))
    {
      admin.Note($"{row.ServiceName} {row.Instance.InstanceId}: {row.StateText}; " + string.Join(", ", row.Checks.Select(c => c.Name + " " + c.Check.Status)));
      LiveSession.Expect(row.Checks.Count > 0 && row.Checks.All(c => c.IsHealthy), $"Every check of {row.ServiceName} ({row.Instance.InstanceId}) is healthy.");
    }

    admin.Note("Problems: " + (health.Problems.Count == 0 ? "none" : string.Join("; ", health.Problems.Select(p => p.Problem.Code + " " + p.Problem.Severity))));
    LiveSession.Expect(health.Problems.All(p => p.Problem.Code != "no-instance"), "No service is reported missing.");
    LiveSession.Expect(health.UploadDays.Sum(d => d.Uploads) > 0, "Uploads per day counts today's uploads.");
    admin.SaveScreenshot("system-health-status");

    await RefreshAndRemoveAsync(admin, health, ct);

    foreach (string name in (string[])["LiveChart", "UploadsChart", "StageTimesChart"])
    {
      CartesianChart chart = admin.Find<CartesianChart>(name);
      chart.BringIntoView();
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(chart.IsEffectivelyVisible && chart.Bounds.Height > 0, $"{name} is shown.");
      LiveSession.Expect(chart.Series.Any(), $"{name} has series to draw.");
    }

    // LiveCharts draws on its own throttled timer, not on the dispatcher's queue: let it catch up.
    await SettleAsync(ct);
    admin.SaveScreenshot("system-health-charts");
  }

  private static async Task RefreshAndRemoveAsync(LiveSession admin, SystemHealthViewModel health, CancellationToken ct)
  {
    int points = health.LivePoints.Count;
    admin.Click(admin.Find<Button>("RefreshStatusButton"));
    await admin.WaitForAsync(() => health.LivePoints.Count > points && !health.RefreshNowCommand.IsRunning, "Refresh to load the page again", ct);
    LiveSession.Expect(health.Error is null, "Refresh loaded without an error: " + health.Error);

    LiveSession.Expect(health.CanMaintain, "The admin may remove services.");
    if (health.Services.FirstOrDefault(r => r.CanRemove) is not { } gone)
    {
      admin.Note("Every listed service is running, so there was none to remove.");
      return;
    }

    // The rows are made anew by each poll, so the button is looked up right before the click.
    Button RemoveButton() => admin.Find<ItemsControl>("ServiceRows").GetVisualDescendants().OfType<Button>()
      .First(b => b.Classes.Contains("removeService") && b.DataContext is ServiceRowItem row && row.Instance.InstanceId == gone.Instance.InstanceId);
    RemoveButton().BringIntoView();
    Dispatcher.UIThread.RunJobs();
    admin.Click(RemoveButton());
    LiveSession.Expect(health.PendingRemove?.InstanceIds.SequenceEqual([gone.Instance.InstanceId]) == true, "Remove asks about the clicked service.");
    admin.Find<Control>("RemoveConfirm").BringIntoView();
    Dispatcher.UIThread.RunJobs();
    admin.SaveScreenshot("system-health-remove");
    admin.Click(admin.Find<Button>("ConfirmRemoveButton"));
    await admin.WaitForAsync(() => health.RemoveResult is not null, "the removal's result", ct);
    admin.Note($"{gone.ServiceName} {gone.Instance.InstanceId} ({gone.StateText}): {health.RemoveResult}");
    LiveSession.Expect(health.Services.All(r => r.Instance.InstanceId != gone.Instance.InstanceId), "The removed service left the list.");
    LiveSession.Expect(health.Services.Any(r => r.IsLive), "The running services stayed.");
    admin.SaveScreenshot("system-health-removed");
  }

  private static async Task SearchIndexAsync(LiveSession admin, LiveUpload upload, CancellationToken ct)
  {
    admin.Click(admin.Find<Button>("NavSearchIndex"));
    SearchIndexViewModel index = admin.ViewModel.Settings.SearchIndex;
    await admin.WaitForAsync(() => index.Report is { Index: not null } && index.Cluster is not null && !index.IsRebuilding, "the search index page with no rebuild running", ct);
    SearchIndexReport before = Report(index);
    admin.Note($"Before: {before.Alias} → {before.Index}, {before.IndexedSheets} of {before.StoredSheets} pages, {before.Shards} shard(s), {before.Replicas} replica(s).");
    LiveSession.Expect(index.CanMaintain, "The admin may maintain the index.");

    admin.Click(admin.Find<Button>("OpenRebuildButton"));
    await admin.WaitForAsync(() => index.IsRebuildDialogOpen, "the rebuild dialog", ct);
    LiveSession.Expect(index.RebuildShards == before.Shards && index.RebuildReplicas == before.Replicas, "The dialog starts from the live index's shards and replicas.");
    admin.SaveScreenshot("system-health-rebuild-dialog");
    admin.Click(admin.Find<Button>("StartRebuildButton"));
    await admin.WaitForAsync(() => !index.IsRebuildDialogOpen && (index.IsRebuilding || index.RecentRebuilds.Count > before.RecentRebuilds.Count), "the rebuild to start", ct);
    bool runningWhileSearching = index.IsRebuilding;
    if (runningWhileSearching)
    {
      admin.SaveScreenshot("system-health-rebuilding");
    }

    admin.ViewModel.ShowSearchCommand.Execute(null);
    await admin.SearchForAsync(upload, ct);
    admin.Note(runningWhileSearching ? "Searched while the rebuild ran: found." : "The rebuild finished before the search; it found the document.");

    admin.Click(admin.Find<Button>("RailSettings"));
    admin.Click(admin.Find<Button>("NavSearchIndex"));
    await WaitLongAsync(() => !index.IsRebuilding && Report(index).Index != before.Index, "the rebuild to finish", ct);
    IReadOnlyList<SearchIndexRebuild> recent = Report(index).RecentRebuilds;
    SearchIndexRebuild? last = recent.Count > 0 ? recent[0] : null;
    LiveSession.Expect(last is { State: "done" }, $"The last rebuild is done (got {last?.State}: {last?.LastError}).");
    await admin.WaitForAsync(() => Report(index).IndexedSheets == Report(index).StoredSheets, "the new index to hold every page", ct);
    SearchIndexReport after = Report(index);
    admin.Note($"After: {after.Alias} → {after.Index}, {after.IndexedSheets} of {after.StoredSheets} pages.");
    LiveSession.Expect(after.Index is not null && after.Index != before.Index, $"The alias moved to a new index ({before.Index} → {after.Index}).");
    LiveSession.Expect(after.IndexedSheets == after.StoredSheets, "The new index holds as many pages as PostgreSQL.");
    admin.SaveScreenshot("system-health-search-index");

    admin.ViewModel.ShowSearchCommand.Execute(null);
    await admin.SearchForAsync(upload, ct);
    LiveSession.Expect(admin.ViewModel.Search.Results[0].BundleId == upload.BundleId, "The new index finds the uploaded document.");
  }

  private static async Task SettleAsync(CancellationToken ct)
  {
    for (int i = 0; i < 10; i++)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
    }
  }

  private static SearchIndexReport Report(SearchIndexViewModel index) =>
    index.Report ?? throw new LiveCheckFailedException("The search index page has no report.");

  // Like LiveSession.WaitForAsync, for longer than its default.
  private static async Task WaitLongAsync(Func<bool> condition, string what, CancellationToken ct, TimeSpan? wait = null)
  {
    DateTimeOffset deadline = DateTimeOffset.UtcNow + (wait ?? RebuildWait);
    while (!condition())
    {
      if (DateTimeOffset.UtcNow > deadline)
      {
        throw new LiveCheckFailedException($"Timed out waiting for {what}.");
      }

      Dispatcher.UIThread.RunJobs();
      await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
    }
  }
}