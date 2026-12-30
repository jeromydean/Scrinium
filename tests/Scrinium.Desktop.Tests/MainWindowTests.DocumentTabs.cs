using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// UI-18 / VIEW-2: the document tab's toolbar, find, the page strip, matching pages on the search
// screen, the preview's Hits tab, the rail's Open and Show OCR text.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task ViewerToolbar_ZoomAndRotateButtons_ChangeTheView()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      DocumentViewModel document = Active(viewModel);

      Click(window, Find<Button>(window, "ZoomInButton"));
      Assert.Equal((ZoomFit.None, 125), (document.View.Fit, document.View.Percent));
      Assert.Equal("125%", (Find<ComboBox>(window, "ZoomBox").SelectedItem as ZoomOption)?.Label);
      Click(window, Find<Button>(window, "ZoomOutButton"));
      Click(window, Find<Button>(window, "ZoomOutButton"));
      Assert.Equal(75, document.View.Percent);
      Click(window, Find<Button>(window, "RotateButton"));

      Assert.Equal(90, document.View.Rotation);
      Assert.Same(document.View, Find<PdfPageView>(window, "PageView").View);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ViewerPanel_CtrlPlusMinusAndZero_Zoom()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      DocumentViewModel document = Active(viewModel);

      PressCtrl(window, Key.OemPlus, PhysicalKey.Equal);
      Assert.Equal(125, document.Zoom.Percent);
      PressCtrl(window, Key.OemMinus, PhysicalKey.Minus);
      PressCtrl(window, Key.OemMinus, PhysicalKey.Minus);
      Assert.Equal(75, document.Zoom.Percent);
      PressCtrl(window, Key.D0, PhysicalKey.Digit0);

      Assert.Equal(ZoomOption.FitWidth, document.Zoom);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PageArea_CtrlWheel_Zooms()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Control area = Find<Border>(window, "PageArea");
      Point center = area.TranslatePoint(new Point(area.Bounds.Width / 2, area.Bounds.Height / 2), window) ?? default;

      window.MouseWheel(center, new Vector(0, 1), RawInputModifiers.Control);
      Dispatcher.UIThread.RunJobs();
      Assert.Equal(125, Active(viewModel).Zoom.Percent);
      window.MouseWheel(center, new Vector(0, -1), RawInputModifiers.Control);
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(100, Active(viewModel).Zoom.Percent);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PageBox_NumberAndEnter_GoesToThatPageAndOutOfRangePutsTheNumberBack()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 4);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);
      TextBox box = Find<TextBox>(window, "PageBox");
      Assert.Equal("/ 4", Find<TextBlock>(window, "PageCountText").Text);

      TypeInto(window, box, "3");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => IsDocumentShown(viewModel) && Active(viewModel).CurrentIndex == 2);
      Assert.Equal("Sheet 3 of 4", ShownPage(window));

      TypeInto(window, box, "9");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => box.Text == "3");

      Assert.Equal(2, Active(viewModel).CurrentIndex);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task StripToggle_Clicked_HidesTheStripForThisTabOnly()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 1, 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      Assert.True(IsShown(window, "PageStrip"));

      Click(window, Find<Control>(window, "StripToggle"));
      Assert.False(IsShown(window, "PageStrip"));
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      Assert.True(IsShown(window, "PageStrip"));
      viewModel.Documents.Activate(viewModel.Documents.Documents[0]);

      Assert.False(IsShown(window, "PageStrip"));
      Assert.False(viewModel.Documents.Documents[0].PagesPanel.IsOpen);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FindBox_CtrlFThenEnter_FindsAndF3AndShiftF3MoveBetweenMatchingPages()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 6);
    AnswerFind(apiClient, "harbor", 512, sheets, 1, 3, 4);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);
      DocumentViewModel document = Active(viewModel);

      PressCtrl(window, Key.F, PhysicalKey.F);
      TextBox find = Find<TextBox>(window, "FindInDocumentBox");
      Assert.True(find.IsFocused);
      window.KeyTextInput("harbor");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => IsDocumentShown(viewModel) && document.CurrentIndex == 1);
      Assert.Equal("1 of 3", Find<TextBlock>(window, "FindStatusText").Text);

      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      await WaitForAsync(() => IsDocumentShown(viewModel) && document.CurrentIndex == 3);
      Find<DockPanel>(window, "ViewerPanel").Focus();
      PressKey(window, Key.F3, PhysicalKey.F3);
      await WaitForAsync(() => IsDocumentShown(viewModel) && document.CurrentIndex == 4);
      PressKey(window, Key.F3, PhysicalKey.F3);
      await WaitForAsync(() => IsDocumentShown(viewModel) && document.CurrentIndex == 1);
      PressKey(window, Key.F3, PhysicalKey.F3, RawInputModifiers.Shift);
      await WaitForAsync(() => IsDocumentShown(viewModel) && document.CurrentIndex == 4);

      Assert.Equal("3 of 3", Find<TextBlock>(window, "FindStatusText").Text);
      Assert.Equal(["harbor"], document.View.Marks);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PageStrip_AfterFind_MatchingPagesCarryANumberedDotAndAClickShowsThePage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 4);
    AnswerFind(apiClient, "harbor", 512, sheets, 1, 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);
      Active(viewModel).FindText = "harbor";
      await Active(viewModel).SubmitFindCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.Equal([null, "1", null, "2"], Enumerable.Range(0, 4).Select(FindMarkOf(window)));
      Click(window, ThumbnailButton(window, 3));
      await WaitForAsync(() => IsDocumentShown(viewModel) && Active(viewModel).CurrentIndex == 3);

      Assert.Equal("2 of 2", Find<TextBlock>(window, "FindStatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FindNote_MatchingPageWithoutTextLayer_IsShownUnderTheToolbar()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 2);
    AnswerFind(apiClient, "harbor", 512, sheets, 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);
      Active(viewModel).FindText = "harbor";
      await Active(viewModel).SubmitFindCommand.ExecuteAsync(null);

      Active(viewModel).ReportPage(new PageInfo(100, false, false, 0));

      Assert.True(IsShown(window, "FindNoteText"));
      Assert.Equal(DocumentViewModel.NoTextLayerNote, Find<TextBlock>(window, "FindNoteText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task OcrTextLayerButton_EnabledOnlyOnAnOcrPageAndKeptPerTab()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 1, 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      DocumentViewModel first = Active(viewModel);
      Assert.False(Find<ToggleButton>(window, "OcrTextLayerButton").IsEffectivelyEnabled);

      first.ReportPage(new PageInfo(100, true, true, 0));
      Dispatcher.UIThread.RunJobs();
      Assert.True(Find<ToggleButton>(window, "OcrTextLayerButton").IsEffectivelyEnabled);
      Click(window, Find<ToggleButton>(window, "OcrTextLayerButton"));
      Assert.True(first.ShowOcrText);
      Assert.True(first.View.ShowOcrText);

      await OpenDocumentAsync(window, viewModel, bundles[1]);
      Assert.False(Find<ToggleButton>(window, "OcrTextLayerButton").IsEffectivelyEnabled);
      Assert.NotEqual(true, Find<ToggleButton>(window, "OcrTextLayerButton").IsChecked);
      viewModel.Documents.Activate(first);
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(true, Find<ToggleButton>(window, "OcrTextLayerButton").IsChecked);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultRow_MatchingPages_AreListedAndAClickOnANumberOpensThatPageWithFind()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 10);
    SearchHit hit = FactsHit(512, 1, "Lease.pdf", null) with
    {
      BundleId = sheets[0],
      SheetId = sheets[0],
      MatchingPages = [new MatchingPage(sheets[2], 3), new MatchingPage(sheets[6], 7), new MatchingPage(sheets[8], 9), new MatchingPage(sheets[9], 10)],
      MatchingPageCount = 7,
    };
    AnswerFind(apiClient, "harbor", 512, sheets, 2, 6, 8, 9);
    FakeTimeProvider clock = LocalClock();
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), searchClock: clock);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(() =>
        {
          clock.Advance(TimeSpan.FromMilliseconds(210));
          return new SearchPage(1, 0, 50, [hit], TookMs: 20, IndexRoundTripMs: 30, ServerMs: 50);
        });
      viewModel.Search.Query = "harbor";
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      await WaitForAsync(() => IsShown(window, "ResultMatchingPages"));

      Control row = Find<Control>(window, "ResultMatchingPages");
      Assert.Equal("Matches on sheets 3, 7, 9 and 4 more", string.Concat(TextsIn(row)));
      TextBlock time = Find<TextBlock>(window, "SearchTimeText");
      Assert.Equal("0.21 s", time.Text);
      string details = Assert.IsType<string>(ToolTip.GetTip(time));
      Assert.StartsWith("Total: 210 ms\n   Server: 50 ms\n", details, StringComparison.Ordinal);
      Assert.Equal(details, AutomationProperties.GetHelpText(time));
      Button seven = row.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "7"));
      Assert.Equal("Open sheet 7", AutomationProperties.GetName(seven));
      Click(window, seven);
      await WaitForAsync(() => IsDocumentShown(viewModel) && IsShown(window, "ViewerPanel") && Active(viewModel).FindStatus.Length > 0);

      Assert.Equal("Sheet 7 of 10", ShownPage(window));
      Assert.Equal("harbor", Find<TextBox>(window, "FindInDocumentBox").Text);
      Assert.Equal("2 of 4", Find<TextBlock>(window, "FindStatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultsHeader_BlankQuery_ShowsTheTimeAndNoMatchingPages()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 1, count: 1);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);

      Assert.True(IsShown(window, "SearchTimeText"));
      Assert.False(IsShown(window, "ResultMatchingPages"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PreviewHitsTab_Clicked_ListsTheMatchingPagesAndAClickShowsThatPage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 4);
    SearchHit hit = FactsHit(512, 1, "Lease.pdf", null) with
    {
      BundleId = sheets[0],
      SheetId = sheets[0],
      MatchingPages = [new MatchingPage(sheets[0], 1), new MatchingPage(sheets[2], 3)],
      MatchingPageCount = 2,
    };
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(new SearchPage(1, 0, 50, [hit], TookMs: 20));
      viewModel.Search.Query = "harbor";
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      viewModel.Search.SelectedResult = viewModel.Search.Results[0];
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading && viewModel.Search.Preview.PageLabel.Length > 0);

      Click(window, Find<Button>(window, "PreviewTabHits"));
      await WaitForAsync(() => IsShown(window, "PreviewHitsPanel"));
      Assert.False(IsShown(window, "PreviewPagePanel"));
      List<Button> hits = [.. Find<ItemsControl>(window, "PreviewHitsList").GetVisualDescendants().OfType<Button>()];
      Assert.Equal(["Sheet 1", "Sheet 3"], hits.Select(AutomationProperties.GetName));
      await WaitForAsync(() => viewModel.Search.Preview.Hits.All(h => h.Image is not null));
      Click(window, hits[1]);
      await WaitForAsync(() => !viewModel.Search.Preview.IsLoading && viewModel.Search.Preview.CurrentSheetId == sheets[2]);

      Assert.True(IsShown(window, "PreviewPagePanel"));
      Assert.Equal("Sheet 3 of 4", Find<TextBlock>(window, "PreviewPageText").Text);
      Assert.Contains("selected", Find<Button>(window, "PreviewTabPreview").Classes);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RailOpen_DocumentsOpen_ShowsTheirNumberAndActivatesTheLastOne()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 1, 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Button open = Find<Button>(window, "RailOpen");
      Assert.False(open.IsEffectivelyEnabled);
      Assert.False(IsShown(window, "RailOpenBadge"));
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      Assert.Equal(["2"], TextsIn(Find<Border>(window, "RailOpenBadge")));
      Assert.Contains("active", open.Classes);

      Click(window, Find<Button>(window, "RailSearch"));
      Assert.True(viewModel.Documents.IsSearchActive);
      Assert.Contains("active", Find<Button>(window, "RailSearch").Classes);
      Assert.DoesNotContain("active", open.Classes);
      Click(window, open);

      Assert.Same(viewModel.Documents.Documents[1], viewModel.Documents.ActiveDocument);
      Assert.Equal("Open bundles", AutomationProperties.GetName(open));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DocumentTab_FindActive_SavesLightAndDarkScreenshots()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 5);
    AnswerFind(apiClient, "harbor street", 512, sheets, 0, 2, 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await viewModel.Documents.OpenAsync(sheets[0], sheets[2], "harbor street");
      await WaitForAsync(() => IsDocumentShown(viewModel) && IsShown(window, "ViewerPanel"));
      await WaitForAsync(() => Active(viewModel).Thumbnails.Take(3).All(t => t.Image is not null));
      Assert.Equal("2 of 3", Find<TextBlock>(window, "FindStatusText").Text);

      string light = ViewCapture.SavePng(window, "document-tab-find-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "document-tab-find-dark");

      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  private static void AnswerFind(Mock<IScriniumApiClient> apiClient, string query, long documentNumber, List<Guid> sheets, params int[] indexes)
  {
    SearchHit hit = new(sheets[0], sheets[0], 1, documentNumber, MatchingPages: [.. indexes.Select(i => new MatchingPage(sheets[i], i + 1))], MatchingPageCount: indexes.Length);
    apiClient.Setup(c => c.FindInDocumentAsync(query, documentNumber, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, 1, [hit]));
  }

  // The strip entry's accent dot number, or null when it has none.
  private static Func<int, string?> FindMarkOf(Window window) => index =>
  {
    Border mark = ThumbnailButton(window, index).GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FindMark");
    return mark.IsVisible ? TextsIn(mark).Single() : null;
  };

  private static void PressKey(Window window, Key key, PhysicalKey physicalKey, RawInputModifiers modifiers = RawInputModifiers.None)
  {
    window.KeyPress(key, modifiers, physicalKey, null);
    window.KeyRelease(key, modifiers, physicalKey, null);
    Dispatcher.UIThread.RunJobs();
  }

  // Clicks into the box, selects its text and types over it.
  private static void TypeInto(Window window, TextBox box, string text)
  {
    Click(window, box);
    box.SelectAll();
    window.KeyTextInput(text);
    Dispatcher.UIThread.RunJobs();
  }
}