using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model.Core;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Docking;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// DOCK-1: the search screen is the dock's first tab; opened documents are tabs beside it.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task Dock_SignedIn_ShowsTheSearchWithoutATabStrip()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Assert.Empty(TabItems(window));
      Assert.False(IsTabStripShown(window));
      // Only the dock's 1 px border is above the search.
      Assert.Equal(TopOf(window, Find<Control>(window, "DocumentDock")) + 1, TopOf(window, Find<Control>(window, "SearchArea")));

      viewModel.Search.Query = "invoice";
      await viewModel.Search.SearchCommand.ExecuteAsync(null);

      Assert.False(IsTabStripShown(window));
      Assert.True(Find<DockPanel>(window, "ResultsPanel").IsEffectivelyVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Tabs_ThreeDocumentsOpened_ShowInOpenOrderWithoutTheSearchAndTheLastIsActive()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431, 10440);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      foreach (Guid bundle in bundles)
      {
        await OpenDocumentAsync(window, viewModel, bundle);
      }

      List<DocumentTabStripItem> tabs = TabItems(window);
      Assert.Equal(["Document 10423", "Document 10431", "Document 10440"], tabs.Select(t => ((DocumentTab)t.DataContext!).Title));
      Assert.True(tabs[2].IsActive);
      Assert.Equal(PdfOf(bundles[2]), Find<PdfPageView>(window, "PageView").Pdf);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task OpenResult_BundleAlreadyOpen_ActivatesItsTabInsteadOfOpeningAnother()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);

      await OpenDocumentAsync(window, viewModel, bundles[0]);

      Assert.Equal(2, TabItems(window).Count);
      Assert.Equal(bundles[0], Active(viewModel).BundleId);
      Assert.True(TabItem(window, Active(viewModel)).IsActive);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TabItem_Clicked_ActivatesThatTab()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      DocumentViewModel first = viewModel.Documents.Documents[0];

      Click(window, TabItem(window, first));
      await WaitForAsync(() => IsShown(window, "ViewerPanel"));

      Assert.Same(first, viewModel.Documents.ActiveDocument);
      Assert.Equal(PdfOf(bundles[0]), Find<PdfPageView>(window, "PageView").Pdf);
      Assert.True(Find<DockPanel>(window, "ViewerPanel").IsFocused);

      Click(window, Find<Button>(window, "RailSearch"));
      await WaitForAsync(() => IsShown(window, "ResultsPanel"));

      Assert.True(viewModel.Documents.IsSearchActive);
      Assert.False(IsShown(window, "ViewerPanel"));
      Assert.Equal(2, viewModel.Documents.Documents.Count);
      Assert.Equal(2, TabItems(window).Count);
      Assert.DoesNotContain(TabItems(window), t => t.IsSelected);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TabCloseButton_Clicked_ClosesTheDocumentAndActivatesTheOneBefore()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      DocumentViewModel first = viewModel.Documents.Documents[0];
      DocumentViewModel second = viewModel.Documents.Documents[1];

      Click(window, CloseButton(TabItem(window, second)));
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 1);

      Assert.Same(first, viewModel.Documents.ActiveDocument);
      Assert.Single(TabItems(window));
      Assert.True(TabItem(window, first).IsActive);
      await WaitForAsync(() => IsShown(window, "ViewerPanel"));
      Assert.Equal(PdfOf(bundles[0]), Find<PdfPageView>(window, "PageView").Pdf);
    }
    finally
    {
      window.Close();
    }
  }

  // Dock would activate the tab before (here the search); the workspace's rule, the next one, wins.
  [AvaloniaFact]
  public async Task TabCloseButton_MiddleTabActive_ActivatesTheNextDocumentNotTheSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431, 10440);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      foreach (Guid bundle in bundles)
      {
        await OpenDocumentAsync(window, viewModel, bundle);
      }

      DocumentViewModel first = viewModel.Documents.Documents[0];
      DocumentViewModel second = viewModel.Documents.Documents[1];
      Click(window, TabItem(window, first));
      await WaitForAsync(() => viewModel.Documents.ActiveDocument == first);

      Click(window, CloseButton(TabItem(window, first)));
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 2);

      Assert.Same(second, viewModel.Documents.ActiveDocument);
      Assert.True(TabItem(window, second).IsActive);
      await WaitForAsync(() => IsShown(window, "ViewerPanel"));
      Assert.Equal(PdfOf(bundles[1]), Find<PdfPageView>(window, "PageView").Pdf);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CtrlW_DocumentActive_ClosesItAndTheLastOneLeavesTheSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);

      PressCtrl(window, Key.W, PhysicalKey.W);
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 1 && IsShown(window, "ViewerPanel"));
      Assert.Equal(bundles[0], Active(viewModel).BundleId);
      Assert.Single(TabItems(window));

      PressCtrl(window, Key.W, PhysicalKey.W);
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 0);

      Assert.True(viewModel.Documents.IsSearchActive);
      Assert.Empty(TabItems(window));
      await WaitForAsync(() => IsShown(window, "ResultsPanel"));

      // With only the search, there is no tab strip, and Ctrl+W closes nothing.
      Assert.False(IsTabStripShown(window));
      PressCtrl(window, Key.W, PhysicalKey.W);
      Assert.True(IsShown(window, "ResultsPanel"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CtrlTab_TwoDocuments_MovesThroughTheTabsWrappingThroughTheSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);

      PressCtrl(window, Key.Tab, PhysicalKey.Tab);
      Assert.True(viewModel.Documents.IsSearchActive);
      Assert.True(IsShown(window, "ResultsPanel"));

      PressCtrl(window, Key.Tab, PhysicalKey.Tab);
      Assert.Equal(bundles[0], Active(viewModel).BundleId);
      Assert.True(TabItem(window, Active(viewModel)).IsActive);

      window.KeyPress(Key.Tab, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.Tab, null);
      window.KeyRelease(Key.Tab, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.Tab, null);
      Dispatcher.UIThread.RunJobs();
      Assert.True(viewModel.Documents.IsSearchActive);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PageKeys_TwoDocumentsOpen_FlipOnlyTheActiveOne()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      DocumentViewModel first = viewModel.Documents.Documents[0];
      DocumentViewModel second = viewModel.Documents.Documents[1];
      await WaitForAsync(() => Find<DockPanel>(window, "ViewerPanel").IsFocused);

      window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
      await WaitForAsync(() => second.CurrentIndex == 1 && !second.IsLoading);

      Assert.Equal(0, first.CurrentIndex);
      Assert.Equal("Sheet 2 of 2", ShownPage(window));

      window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
      window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
      await WaitForAsync(() => second.CurrentIndex == 0 && !second.IsLoading);
      Assert.Equal(0, first.CurrentIndex);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Search_DocumentOpen_HasNoTabAndCantBeClosedOrMoved()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      ScriniumDockFactory factory = window.DockFactory ?? throw new InvalidOperationException("No dock.");
      Assert.False(factory.Search.CanClose);
      Assert.False(factory.Search.CanDrag);
      Assert.False(factory.Search.CanFloat);
      Assert.Same(factory.Documents, factory.Search.Owner);
      Assert.IsType<DocumentTab>(Assert.Single(TabItems(window)).DataContext);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TabDraggedToTheRightEdge_TwoDocuments_SplitsThePaneAndShowsBoth()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      ScriniumDockFactory factory = window.DockFactory ?? throw new InvalidOperationException("No dock.");
      DocumentViewModel second = viewModel.Documents.Documents[1];
      DocumentTab secondTab = window.DockSync?.TabOf(second) ?? throw new InvalidOperationException("No tab.");

      DragTo(window, TabItem(window, second), RightEdgeOf(window, DocumentArea(window)));
      await WaitForAsync(() => DocumentAreas(window).Count == 2);

      Assert.NotSame(factory.Documents, secondTab.Owner);
      Assert.Equal(2, viewModel.Documents.Documents.Count);
      // Each pane shows its own document's page: the second on the right, the first (now active in
      // the left pane) beside it.
      List<PdfPageView> pages = window.GetVisualDescendants().OfType<PdfPageView>().Where(p => p.Name == "PageView" && p.IsEffectivelyVisible).ToList();
      Assert.Equal(2, pages.Count);
      Assert.Contains(pages, p => p.Pdf is { } pdf && pdf.SequenceEqual(PdfOf(bundles[1])));
      Assert.Contains(pages, p => p.Pdf is { } pdf && pdf.SequenceEqual(PdfOf(bundles[0])));
      string path = ViewCapture.SavePng(window, "dock-split-light");
      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SignOut_DocumentsOpen_LeavesOnlyTheSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);

      ClickAccountItem(window, "AccountSignOutItem");
      await WaitForAsync(() => !viewModel.IsSignedIn);

      Assert.Empty(viewModel.Documents.Documents);
      Assert.Empty(TabItems(window));
      Assert.False(IsTabStripShown(window));
      await WaitForAsync(() => IsShown(window, "ResultsPanel"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_ThreeTabsOpen_SavesLightAndDarkPngs()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431, 10440);
    byte[] thumbnail = TestImages.Png(Colors.LightSteelBlue, 30, 42);
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(thumbnail);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      foreach (Guid bundle in bundles)
      {
        await OpenDocumentAsync(window, viewModel, bundle);
      }

      viewModel.Documents.Activate(viewModel.Documents.Documents[0]);
      await WaitForAsync(() => IsShown(window, "ViewerPanel") && Active(viewModel).Thumbnails.All(t => t.Image is not null));
      string light = ViewCapture.SavePng(window, "dock-three-tabs-light");

      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "dock-three-tabs-dark");

      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [Theory]
  [InlineData(Key.W, KeyModifiers.Control, TabGesture.CloseActive)]
  [InlineData(Key.F4, KeyModifiers.Control, TabGesture.CloseActive)]
  [InlineData(Key.Tab, KeyModifiers.Control, TabGesture.Next)]
  [InlineData(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift, TabGesture.Previous)]
  [InlineData(Key.W, KeyModifiers.None, TabGesture.None)]
  [InlineData(Key.Tab, KeyModifiers.None, TabGesture.None)]
  [InlineData(Key.W, KeyModifiers.Control | KeyModifiers.Shift, TabGesture.None)]
  public void TabGestureOf_Keys_MapsOnlyTheTabShortcuts(Key key, KeyModifiers modifiers, TabGesture expected)
  {
    Assert.Equal(expected, MainWindow.TabGestureOf(key, modifiers));
  }

  // The active document; fails the test when the search tab is active.
  private static DocumentViewModel Active(MainWindowViewModel viewModel) =>
    viewModel.Documents.ActiveDocument ?? throw new InvalidOperationException("No document is active.");

  // A document is active and its page (or its error) is shown.
  private static bool IsDocumentShown(MainWindowViewModel viewModel) =>
    viewModel.Documents.ActiveDocument is { IsLoading: false };

  // True when a control with the name is in the window and visible: the hidden tabs' views are not
  // in the window at all.
  private static bool IsShown(Window window, string name)
  {
    Dispatcher.UIThread.RunJobs();
    return window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);
  }

  private static List<DocumentTabStripItem> TabItems(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. window.GetVisualDescendants().OfType<DocumentTabStripItem>().Where(t => t.IsEffectivelyVisible)];
  }

  private static DocumentTabStripItem TabItem(Window window, DocumentViewModel document) =>
    TabItems(window).Single(t => t.DataContext is DocumentTab tab && ReferenceEquals(tab.Document, document));

  private static bool IsTabStripShown(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return window.GetVisualDescendants().OfType<DocumentTabStrip>().Any(t => t.IsEffectivelyVisible && t.Bounds.Height > 0);
  }

  private static double TopOf(Window window, Control control) =>
    control.TranslatePoint(new Point(0, 0), window)?.Y ?? throw new InvalidOperationException("The control is not in the window.");

  private static Button CloseButton(DocumentTabStripItem tab) =>
    tab.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible);

  // The panes that show a document dock's tabs and content.
  private static List<DocumentControl> DocumentAreas(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. window.GetVisualDescendants().OfType<DocumentControl>().Where(c => c.IsEffectivelyVisible)];
  }

  private static DocumentControl DocumentArea(Window window) => Assert.Single(DocumentAreas(window));

  private static Point RightEdgeOf(Window window, Control area) =>
    area.TranslatePoint(new Point(area.Bounds.Width - 12, area.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The area is not in the window.");

  // A real drag with the left button held: press on the control, move in steps, release at the target.
  private static void DragTo(Window window, Control control, Point target)
  {
    Dispatcher.UIThread.RunJobs();
    Point start = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The control is not in the window.");
    window.MouseDown(start, MouseButton.Left);
    for (int i = 1; i <= 20; i++)
    {
      Point step = new(start.X + ((target.X - start.X) * i / 20), start.Y + ((target.Y - start.Y) * i / 20));
      window.MouseMove(step, RawInputModifiers.LeftMouseButton);
      Dispatcher.UIThread.RunJobs();
    }

    window.MouseUp(target, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }

  private static void PressCtrl(Window window, Key key, PhysicalKey physicalKey)
  {
    window.KeyPress(key, RawInputModifiers.Control, physicalKey, null);
    window.KeyRelease(key, RawInputModifiers.Control, physicalKey, null);
    Dispatcher.UIThread.RunJobs();
  }

  // Two-page bundles with the given document numbers; the first sheet's id is the bundle's id.
  private static List<Guid> AnswerBundles(Mock<IScriniumApiClient> apiClient, params long[] documentNumbers)
  {
    AnswerSearchWith(apiClient);
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
    List<Guid> bundles = [];
    foreach (long number in documentNumbers)
    {
      Guid bundle = Guid.NewGuid();
      apiClient.Setup(c => c.GetBundleSheetsAsync(bundle, It.IsAny<CancellationToken>()))
        .ReturnsAsync(new BundleSheets(bundle, number, [new BundleSheet(bundle, 1), new BundleSheet(Guid.NewGuid(), 2)]));
      bundles.Add(bundle);
    }

    return bundles;
  }
}