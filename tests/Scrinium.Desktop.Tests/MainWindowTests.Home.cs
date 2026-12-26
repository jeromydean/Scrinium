using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Home;

namespace Scrinium.Desktop.Tests;

// UI-23a: Home, driven with real clicks.
public sealed partial class MainWindowTests
{
  // The clock's day is Tuesday 22 Dec 2026.
  private static readonly DateOnly HomeMonday = new(2026, 12, 21);
  private static readonly DateOnly HomeFirstWeek = HomeMonday.AddDays(-7 * 25);

  private static UploadEntry HomeUpload(string fileName, string state, string? stage = null, UploadProgress? progress = null, string? reason = null) =>
    new(Guid.NewGuid(), Guid.NewGuid(), 7, fileName, "application/pdf", 1000, 1, false, new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero), UploadEntry.You, state, stage,
      stage is null ? [] : [new UploadStage("Convert", "done"), new UploadStage(stage, "active"), new UploadStage("Attach", "pending")], progress, reason, state == UploadEntry.ReadyState, false);

  private static Mock<IScriniumApiClient> HomeApi(bool routed = true, bool empty = false)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    apiClient.Setup(c => c.GetAccessTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<AccessTagSummary>(
      routed ? [new AccessTagSummary(CodingTagId, "Coding", "teal", null, [], false, true)] : [], "a"));
    string[] titles = ["Lease agreement, 14 Harbor Street", "Invoice INV-2207", "Intake scan", "Insurance certificate", "Board minutes", "Vendor quote"];
    List<SearchHit> hits = empty ? [] : titles.Select((t, i) => PropertiesHit(10_423 + i, t, null)).ToList();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, SearchFilters filters, SearchSort _, int offset, int limit, CancellationToken _) =>
        new SearchPage(empty ? 0 : filters.RoutedToMe ? 23 : filters.UploadedBy.Count > 0 ? 412 : 48_212, offset, limit, hits.Take(limit).ToList()));
    apiClient.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, SearchFilters filters, int _, int _, CancellationToken _) => PanelFacets() with
      {
        Uploaded = new FacetHistogram("week", "UTC", empty ? [] : Enumerable.Range(0, 26).Select(i => new FacetHistogramBucket(HomeFirstWeek.AddDays(7 * i), filters.DocumentTypeIds.Count > 0 ? 180 + (5 * i) : 700 + (20 * i))).ToList()),
      });
    apiClient.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList(
        empty ? [] :
        [
          HomeUpload("site-survey-2026-12.tiff", UploadEntry.ProcessingState, "OCR", new UploadProgress(14, 38)),
          HomeUpload("tenant-handbook.docx", UploadEntry.ProcessingState, "Convert"),
          HomeUpload("payroll-summary-q4.xlsx", UploadEntry.FailedState, reason: "The file is password-protected."),
          HomeUpload("vendor-quote-roof.png", UploadEntry.ReadyState),
        ],
        null,
        empty ? new UploadCounts(0, 0, 0, 0) : new UploadCounts(9, 7, 2, 5)));
    byte[] page = TestImages.Png(Colors.LightSteelBlue, 60, 80);
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(page);
    return apiClient;
  }

  private static async Task<(MainWindow Window, MainWindowViewModel ViewModel)> ShowHomeAsync(Mock<IScriniumApiClient> apiClient, double width = 1440, bool animated = false)
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    window.Width = width;
    Find<WeeklyTypeChartView>(window, "HomeChart").IsAnimated = animated;
    await SignInWithListsAsync(viewModel);
    Click(window, Find<Button>(window, "RailHome"));
    await viewModel.Home.Pending;
    Dispatcher.UIThread.RunJobs();
    return (window, viewModel);
  }

  // LiveCharts draws on its own throttled timer (real time).
  private static async Task<WeeklyTypeChartView> DrawnHomeChartAsync(MainWindow window)
  {
    WeeklyTypeChartView chart = Find<WeeklyTypeChartView>(window, "HomeChart");
    for (int i = 0; i < 250 && !chart.IsLaidOut; i++)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Delay(20, TestContext.Current.CancellationToken);
    }

    for (int i = 0; i < 10; i++)
    {
      Dispatcher.UIThread.RunJobs();
      AvaloniaHeadlessPlatform.ForceRenderTimerTick();
      await Task.Delay(20, TestContext.Current.CancellationToken);
    }

    Assert.True(chart.IsLaidOut, "The chart was never laid out.");
    return chart;
  }

  private static Point SegmentPoint(MainWindow window, WeeklyTypeChartView chart, int series, int column) =>
    chart.TranslatePoint(chart.PointOf(new ChartSegment(series, column)) ?? throw new InvalidOperationException("No such segment."), window)
      ?? throw new InvalidOperationException("The chart is not in the window.");

  [AvaloniaFact]
  public async Task RailHome_Clicked_ShowsHomeLightAndDark()
  {
    (MainWindow window, MainWindowViewModel viewModel) = await ShowHomeAsync(HomeApi());
    try
    {
      Assert.Contains("active", Find<Button>(window, "RailHome").Classes);
      Assert.DoesNotContain("active", Find<Button>(window, "RailSearch").Classes);
      Assert.True(IsShown(window, "HomeArea"));
      Assert.False(IsShown(window, "DocumentDock"));
      Assert.Contains(N(48_212), TextsIn(Find<Button>(window, "HomeFigureVisible")));
      Assert.Contains(N(23), TextsIn(Find<Button>(window, "HomeFigureRouted")));
      Assert.Contains("warn", Find<Button>(window, "HomeFigureFailed").Classes);
      Assert.Equal(6, Find<ItemsControl>(window, "HomeRecentList").ItemCount);
      Assert.Contains("Lease agreement, 14 Harbor Street", TextsIn(Find<ItemsControl>(window, "HomeRecentList")));
      Assert.Contains("OCR 14 / 38", TextsIn(Find<ItemsControl>(window, "HomeUploadList")));
      Assert.Contains("The file is password-protected.", TextsIn(Find<ItemsControl>(window, "HomeUploadList")));

      WeeklyTypeChartView chart = await DrawnHomeChartAsync(window);
      Assert.StartsWith("Documents added per week, by type, 29 Jun 2026 to 27 Dec 2026; Contract ", AutomationProperties.GetName(chart), StringComparison.Ordinal);
      ViewCapture.SavePng(window, "home-light");
      window.RequestedThemeVariant = ThemeVariant.Dark;
      await DrawnHomeChartAsync(window);
      string dark = ViewCapture.SavePng(window, "home-dark");
      window.RequestedThemeVariant = ThemeVariant.Light;
      Assert.True(File.Exists(dark));
      Assert.True(viewModel.IsHomeShown);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HomeFigure_ThisWeekClicked_SearchesTheWeek()
  {
    (MainWindow window, MainWindowViewModel viewModel) = await ShowHomeAsync(HomeApi());
    try
    {
      Click(window, Find<Button>(window, "HomeFigureThisWeek"));
      await viewModel.PendingHomeSearch;
      Dispatcher.UIThread.RunJobs();

      Assert.True(IsShown(window, "ResultsPanel"));
      Assert.Equal("Uploaded: 21 Dec 2026 \u2013 27 Dec 2026", Assert.Single(viewModel.Search.FilterChips).Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("HomeFigureProcessing", UploadListFilter.InProgress)]
  [InlineData("HomeFigureFailed", UploadListFilter.Failed)]
  [InlineData("HomeShowProcessing", UploadListFilter.Mine)]
  public async Task HomeUploadFigures_Clicked_OpenProcessingAtTheirTab(string button, UploadListFilter tab)
  {
    (MainWindow window, MainWindowViewModel viewModel) = await ShowHomeAsync(HomeApi());
    try
    {
      Click(window, Find<Button>(window, button));

      Assert.True(IsShown(window, "ProcessingArea"));
      Assert.Equal(tab, viewModel.Processing.Filter);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData(1, 20, "Invoice")]
  [InlineData(2, 25, null)]
  public async Task HomeChart_SegmentClicked_SearchesItsWeekAndType(int series, int column, string? type)
  {
    (MainWindow window, MainWindowViewModel viewModel) = await ShowHomeAsync(HomeApi());
    try
    {
      WeeklyTypeChartView chart = await DrawnHomeChartAsync(window);
      Point point = SegmentPoint(window, chart, series, column);

      window.MouseMove(point);
      Dispatcher.UIThread.RunJobs();
      Border tip = chart.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Tip");
      Assert.True(tip.IsVisible);
      Assert.Equal("Week of " + HomeFirstWeek.AddDays(7 * column).ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + (column == 25 ? ", so far" : ""), TextsIn(tip)[0]);
      Assert.Equal(["Other", "Invoice", "Contract", "Total"], TextsIn(tip).Where((_, i) => i % 2 == 1));
      ViewCapture.SavePng(window, "home-tooltip-" + column);

      window.MouseDown(point, MouseButton.Left);
      window.MouseUp(point, MouseButton.Left);
      await viewModel.PendingHomeSearch;
      Dispatcher.UIThread.RunJobs();

      DateOnly monday = HomeFirstWeek.AddDays(7 * column);
      Assert.True(viewModel.Search.Filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters filters, out _));
      Assert.Equal((monday, monday.AddDays(6)), (filters.UploadedFrom, filters.UploadedTo));
      Assert.Equal(type is null ? [] : [InvoiceType.Id], filters.DocumentTypeIds);
      Assert.True(IsShown(window, "ResultsPanel"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HomeRecent_Clicked_OpensTheDocument()
  {
    (MainWindow window, MainWindowViewModel viewModel) = await ShowHomeAsync(HomeApi());
    try
    {
      Button first = Find<ItemsControl>(window, "HomeRecentList").GetVisualDescendants().OfType<Button>().First();
      Guid bundleId = viewModel.Home.Recent[0].BundleId;

      Click(window, first);

      Assert.Equal(bundleId, viewModel.Documents.ActiveDocument?.BundleId);
      Assert.False(viewModel.IsHomeShown);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Home_NarrowWindow_StacksTheLowerRowAndScrolls()
  {
    (MainWindow window, _) = await ShowHomeAsync(HomeApi(routed: false), width: 1100);
    try
    {
      Border recent = Find<Border>(window, "HomeRecentCard");
      Border uploads = Find<Border>(window, "HomeUploadsCard");
      Assert.Equal(recent.Bounds.X, uploads.Bounds.X);
      Assert.True(uploads.Bounds.Y >= recent.Bounds.Bottom);
      ScrollViewer scroll = Find<ScrollViewer>(window, "HomeScroll");
      Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
      Assert.False(IsShown(window, "HomeFigureRouted"));
      Assert.Equal(Find<Button>(window, "HomeFigureFailed").Bounds.Right, recent.Bounds.Right, 1.0);
      await DrawnHomeChartAsync(window);
      ViewCapture.SavePng(window, "home-narrow");

      window.Width = 1440;
      Dispatcher.UIThread.RunJobs();
      Assert.Equal(recent.Bounds.Y, uploads.Bounds.Y);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Home_NothingYet_SaysSoAndOffersUpload()
  {
    (MainWindow window, _) = await ShowHomeAsync(HomeApi(routed: false, empty: true));
    try
    {
      Assert.Equal("No documents yet", Find<TextBlock>(window, "HomeChartEmptyText").Text);
      Assert.True(IsShown(window, "HomeUploadButton"));
      Assert.True(IsShown(window, "HomeRecentEmpty"));
      Assert.True(IsShown(window, "HomeUploadsEmpty"));
      Assert.False(IsShown(window, "HomeChart"));
      Assert.DoesNotContain("warn", Find<Button>(window, "HomeFigureFailed").Classes);
      ViewCapture.SavePng(window, "home-empty");
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Home_ChartFails_TryAgainLoadsIt()
  {
    Mock<IScriniumApiClient> apiClient = HomeApi();
    apiClient.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("not now"));
    (MainWindow window, MainWindowViewModel viewModel) = await ShowHomeAsync(apiClient);
    try
    {
      ContentControl state = Find<ContentControl>(window, "HomeChartState");
      Assert.Contains("Couldn't load this.", TextsIn(state));
      Assert.True(IsShown(window, "HomeRecentList"));
      ViewCapture.SavePng(window, "home-chart-failed");
      AnswerFacets(apiClient, PanelFacets() with { Uploaded = new FacetHistogram("week", "UTC", [new FacetHistogramBucket(HomeFirstWeek, 5)]) });

      Click(window, state.GetVisualDescendants().OfType<Button>().Single());

      await WaitForAsync(() => viewModel.Home.HasChart);
      Assert.True(IsShown(window, "HomeChart"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HomeChart_Animated_GrowsOnceAndNotOnARefreshOrThemeChange()
  {
    (MainWindow window, MainWindowViewModel viewModel) = await ShowHomeAsync(HomeApi(), animated: true);
    try
    {
      WeeklyTypeChartView chart = Find<WeeklyTypeChartView>(window, "HomeChart");
      Assert.True(chart.IsGrowing);

      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      Assert.False(chart.IsGrowing);

      window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
      await viewModel.Home.RefreshCommand.ExecutionTask!; // F5 has just started it.
      Dispatcher.UIThread.RunJobs();
      Assert.False(chart.IsGrowing);
    }
    finally
    {
      window.RequestedThemeVariant = ThemeVariant.Light;
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HomeChart_AnimationOff_NeverGrows()
  {
    (MainWindow window, _) = await ShowHomeAsync(HomeApi());
    try
    {
      Assert.False(Find<WeeklyTypeChartView>(window, "HomeChart").IsGrowing);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Home_F5AndEscape_RefreshAndLeave()
  {
    Mock<IScriniumApiClient> apiClient = HomeApi();
    (MainWindow window, MainWindowViewModel viewModel) = await ShowHomeAsync(apiClient);
    try
    {
      int before = apiClient.Invocations.Count(i => i.Method.Name == nameof(IScriniumApiClient.ListUploadsAsync) && i.Arguments[2] is HomeViewModel.UploadCount);
      window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
      Dispatcher.UIThread.RunJobs();
      Assert.Equal(before + 1, apiClient.Invocations.Count(i => i.Method.Name == nameof(IScriniumApiClient.ListUploadsAsync) && i.Arguments[2] is HomeViewModel.UploadCount));

      window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      Dispatcher.UIThread.RunJobs();
      Assert.False(viewModel.IsHomeShown);
      Assert.True(IsShown(window, "DocumentDock"));
    }
    finally
    {
      window.Close();
    }
  }
}