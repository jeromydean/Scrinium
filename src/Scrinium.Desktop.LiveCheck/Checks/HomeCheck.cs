using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Home;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Home;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-23a: Home against the real API. The rail opens it and every part loads; a document uploaded while it shows appears
/// under Your uploads, and the figures, the chart's current column and Recently added follow once it is searchable. A
/// click opens it from Recently added, and a click on the current column's top segment finds it in the results. Saves
/// home-light and home-dark, to compare with design/ui-revamp/ui-23a-home-*.png (best with the sample set loaded).
/// </summary>
public sealed class HomeCheck : ILiveCheck
{
  private const int DrawFrames = 15;
  private static readonly TimeSpan Timeout = LiveUpload.ProcessingTimeout + LiveUpload.IndexTimeout;

  public string Name => "home";

  public string Description => "Home: an upload made while it shows reaches the figures, the chart and Recently added; open it from Home; click this week's column; light and dark screenshots";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    HomeViewModel home = session.ViewModel.Home;
    WeeklyTypeChartView chartView = session.Find<WeeklyTypeChartView>("HomeChart");
    chartView.IsAnimated = false;

    session.Click(session.Find<Button>("RailHome"));
    LiveSession.Expect(session.Find<Control>("HomeArea").IsVisible && !session.Find<Control>("DocumentDock").IsVisible, "The rail's Home shows Home and hides the dock.");
    await session.WaitForAsync(() => home.Pending.IsCompleted && home.RecentPart.IsShown && home.ChartPart.IsShown && home.UploadsPart.IsShown, "every part of Home to load", ct);
    LiveSession.Expect(home.Figures.All(f => !f.HasFailed && (!f.IsVisible || f.Value is not null)), "Every figure has its number.");
    long visible = home.Visible.Value ?? 0;
    long thisWeek = home.AddedThisWeek.Value ?? 0;
    session.Note(string.Join("; ", home.Figures.Where(f => f.IsVisible).Select(f => f.AccessibleName)));

    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string fileName = LiveUpload.FileNameFor(runId);
    await session.ViewModel.Upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new LiveUploadSource(fileName, LiveUpload.SyntheticPdf(runId)) });
    await session.WaitForAsync(() => home.Uploads.Any(u => u.FileName == fileName), "the new upload under Your uploads", ct);

    // Home reloads by itself: nobody presses F5 here.
    await WaitLongAsync(session, () => home.Visible.Value > visible && home.AddedThisWeek.Value > thisWeek && home.Recent.Count > 0 && home.Uploads[0].IsReady && home.Uploads[0].Entry.Indexed, "the figures to count the new upload. Are the processing worker and the Worker running?", ct);
    Guid bundleId = home.Uploads.Single(u => u.FileName == fileName).Entry.BundleId;
    await session.WaitForAsync(() => home.Pending.IsCompleted, "Home to finish loading", ct);
    LiveSession.Expect(home.Recent[0].BundleId == bundleId, "Recently added starts with the new document.");
    LiveSession.Expect(home.Chart is { } c && c.TotalOf(c.Starts.Count - 1) > 0, "The chart's current column holds documents.");

    await home.Thumbnails.WhenIdleAsync();
    await SaveAsync(session, chartView, ct);

    session.Click(session.Find<ItemsControl>("HomeRecentList").GetVisualDescendants().OfType<Button>().First());
    await session.WaitForAsync(() => session.ViewModel.Documents.ActiveDocument?.BundleId == bundleId && !session.ViewModel.IsHomeShown, "the new document to open from Home", ct);

    session.Click(session.Find<Button>("RailHome"));
    await DrawAsync(session, chartView, ct);
    await ClickCurrentColumnAsync(session, chartView, bundleId, ct);
    session.SaveScreenshot("home-week-search");
  }

  // The upload has no type, so it is in the top stack: "Other", or the daily chart's only one.
  private static async Task ClickCurrentColumnAsync(LiveSession session, WeeklyTypeChartView chartView, Guid bundleId, CancellationToken ct)
  {
    WeeklyTypeChart chart = chartView.Chart ?? throw new LiveCheckFailedException("Home has no chart.");
    int column = chart.Starts.Count - 1;
    int series = chart.Series.Count - 1;
    LiveSession.Expect(chart.Series[series].TypeId is null && chart.Series[series].Values[column] > 0, $"The current column has an '{WeeklyTypeChart.OtherName}' segment.");
    Point point = chartView.PointOf(new ChartSegment(series, column)) is Point inChart && chartView.TranslatePoint(inChart, session.Window) is Point inWindow
      ? inWindow
      : throw new LiveCheckFailedException("The current column's segment is not on screen.");
    session.Window.MouseMove(point);
    session.Window.MouseDown(point, MouseButton.Left);
    session.Window.MouseUp(point, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();

    SearchViewModel search = session.ViewModel.Search;
    await session.WaitForAsync(() => !session.ViewModel.IsHomeShown && session.ViewModel.PendingHomeSearch.IsCompleted && !search.IsSearching && search.Results.Count > 0, "the week's search", ct);
    LiveSession.Expect(search.Query.Length == 0 && search.Filters.ActiveCount == 1 && search.QuickFilters.Date.HasSelection, $"Only the week is filtered ({search.QuickFilters.Date.Text}, {search.Filters.ActiveCount} filters).");
    while (!search.Results.Any(r => r.BundleId == bundleId) && search.LoadMoreCommand.CanExecute(null))
    {
      int before = search.Results.Count;
      await search.LoadMoreCommand.ExecuteAsync(null);
      if (search.Results.Count == before)
      {
        break;
      }
    }

    LiveSession.Expect(search.Results.Any(r => r.BundleId == bundleId), $"The week's {search.Results.Count} results hold the new document.");
  }

  private static async Task SaveAsync(LiveSession session, WeeklyTypeChartView chartView, CancellationToken ct)
  {
    ThemeVariant? requested = session.Window.RequestedThemeVariant;
    try
    {
      foreach ((ThemeVariant variant, string name) in new[] { (ThemeVariant.Light, "home-light"), (ThemeVariant.Dark, "home-dark") })
      {
        session.Window.RequestedThemeVariant = variant;
        await DrawAsync(session, chartView, ct);
        session.SaveScreenshot(name);
      }
    }
    finally
    {
      session.Window.RequestedThemeVariant = requested;
      Dispatcher.UIThread.RunJobs();
    }
  }

  // LiveCharts draws a moment after the layout, on its own timer.
  private static async Task DrawAsync(LiveSession session, WeeklyTypeChartView chartView, CancellationToken ct)
  {
    await session.WaitForAsync(() => chartView.IsLaidOut, "the chart to be laid out", ct);
    for (int i = 0; i < DrawFrames; i++)
    {
      Dispatcher.UIThread.RunJobs();
      AvaloniaHeadlessPlatform.ForceRenderTimerTick();
      await Task.Delay(TimeSpan.FromMilliseconds(20), session.Clock, ct);
    }
  }

  private static async Task WaitLongAsync(LiveSession session, Func<bool> condition, string what, CancellationToken ct)
  {
    DateTimeOffset deadline = session.UtcNow + Timeout;
    while (!condition() && session.UtcNow < deadline)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Delay(TimeSpan.FromMilliseconds(100), session.Clock, ct);
    }

    LiveSession.Expect(condition(), $"Timed out after {Timeout.TotalSeconds:0} s waiting for: {what}");
  }
}