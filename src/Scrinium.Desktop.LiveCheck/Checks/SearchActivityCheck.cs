using Avalonia.Controls;
using Avalonia.Threading;
using LiveChartsCore.SkiaSharpView.Avalonia;
using Scrinium.Client.Api.Health;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// ADMIN-4: the window's user searches three times and asks once for similar documents; a second window signed in as the
/// dev admin then opens System status, whose searches card counts all four and draws both charts.
/// </summary>
public sealed class SearchActivityCheck : ILiveCheck
{
  private const int TypedSearches = 3;

  // The bucket must finish (10 s) and a poll must come (5 s).
  private static readonly TimeSpan CountWait = TimeSpan.FromSeconds(30);

  public string Name => "search-activity";

  public string Description => "System status counts and times the user's searches and draws both charts; search-activity screenshot";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");

    MainWindowViewModel adminViewModel = witness.ViewModel;
    MainWindow adminWindow = new() { DataContext = adminViewModel, Width = 1440, Height = 900 };
    // WebView2 can't run headless (as in the main window).
    adminWindow.PageWebViewFactory = () => null;
    adminWindow.Show();
    try
    {
      // Signed in first: the search a window starts with must not be counted as one of the user's.
      if (!adminViewModel.IsSignedIn)
      {
        await adminViewModel.SignInCommand.ExecuteAsync(null);
      }

      LiveSession admin = session.For(adminWindow, adminViewModel, witness.ApiClient, session.Upload);
      await admin.WaitForAsync(() => adminViewModel.CanUseAdmin && !adminViewModel.Search.IsSearching, "the admin's profile with system.health", ct);

      // From the next bucket on, so nothing earlier shares a bucket with the check's searches.
      SearchActivityReport before = (await witness.ApiClient.GetHealthAsync(ct)).Searches;
      DateTime from = await NextBucketAsync(session, before.BucketSeconds, ct);
      for (int i = 0; i < TypedSearches; i++)
      {
        await session.SearchForUploadAsync(ct);
      }

      await session.ApiClient.GetSimilarAsync(session.Upload.BundleId, 10, ct);

      admin.Click(admin.Find<Button>("RailSettings"));
      // Settings opens on the page shown last, which an earlier check may have changed.
      admin.Click(admin.Find<Button>("NavSystemStatus"));
      SystemHealthViewModel health = adminViewModel.Settings.SystemHealth;
      long Counted() => health.SearchReport?.Buckets.Where(b => b.Start >= from).Sum(b => b.Searches.Count) ?? 0;
      DateTimeOffset deadline = session.UtcNow + CountWait;
      while (Counted() < TypedSearches + 1 && session.UtcNow < deadline)
      {
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(TimeSpan.FromMilliseconds(100), session.Clock, ct);
      }

      admin.Note($"Counted {Counted()} searches since {from:HH:mm:ss} UTC. {health.SearchWindowText} {health.SearchLastMinuteText}. {health.SearchBreakdownText}. {health.SearchInstanceText}");
      LiveSession.Expect(Counted() >= TypedSearches + 1, $"System status counts the {TypedSearches} searches and the similar documents within {CountWait.TotalSeconds:0} s.");
      LiveSession.Expect(health.SearchWindowText is { } text && !text.StartsWith("No searches", StringComparison.Ordinal), "The card's text counts searches.");
      LiveSession.Expect(health.SearchPoints.Any(p => p is { RequestMs: > 0, OpenSearchMs: > 0 }), "The searches' API request and OpenSearch round trip are timed.");

      Control card = admin.Find<Control>("SearchesCard");
      card.BringIntoView();
      Dispatcher.UIThread.RunJobs();
      foreach (string name in (string[])["SearchCountChart", "SearchTimeChart"])
      {
        CartesianChart chart = admin.Find<CartesianChart>(name);
        LiveSession.Expect(chart.IsEffectivelyVisible && chart.Bounds.Height > 0, $"{name} is shown.");
        LiveSession.Expect(chart.Series.Any() && chart.Series.All(s => s.Values?.Cast<object>().Any() == true), $"{name} has points to draw.");
      }

      // LiveCharts draws on its own throttled timer, not on the dispatcher's queue: let it catch up.
      for (int i = 0; i < 10; i++)
      {
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(TimeSpan.FromMilliseconds(100), session.Clock, ct);
      }

      admin.SaveScreenshot("search-activity");
    }
    finally
    {
      adminViewModel.Settings.IsShown = false;
      adminWindow.Close();
    }
  }

  // Waits until the next bucket starts and returns its start (UTC).
  private static async Task<DateTime> NextBucketAsync(LiveSession session, int bucketSeconds, CancellationToken ct)
  {
    DateTime start = DateTime.UnixEpoch.AddSeconds(((session.UtcNow.ToUnixTimeSeconds() / bucketSeconds) + 1) * bucketSeconds);
    while (session.UtcNow.UtcDateTime < start)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Delay(TimeSpan.FromMilliseconds(100), session.Clock, ct);
    }

    return start;
  }
}