using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Docking;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// UI-19: documents side by side, in a window of their own, and linked paging.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task OpenBeside_FromTheSearch_MakesABesidePaneAndTheSearchStaysShown()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.Beside);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsShown(window, "ViewerPanel"));

      ScriniumDockFactory factory = Factory(window);
      DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
      IDock beside = Assert.IsAssignableFrom<IDock>(TabOf(window, document).Owner);
      Assert.NotSame(factory.Documents, beside);
      Assert.Same(beside, window.DockSync?.BesideDock);
      Assert.True(IsShown(window, "ResultsPanel"));
      Assert.True(document.IsShown);
      Assert.Same(document, viewModel.Documents.ActiveDocument);
      DocumentControl right = DocumentAreas(window).Single(a => a.DataContext == beside);
      DocumentControl left = DocumentAreas(window).Single(a => a.DataContext == factory.Documents);
      Assert.True(LeftOf(window, right) > LeftOf(window, left));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task OpenBeside_Twice_TheSecondIsATabInTheBesidePane()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.Beside);
      viewModel.Documents.ActivateSearch();
      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => IsDocumentShown(viewModel));

      Assert.Equal(2, DocumentAreas(window).Count);
      DocumentTab first = TabOf(window, viewModel.Documents.Documents[0]);
      DocumentTab second = TabOf(window, viewModel.Documents.Documents[1]);
      Assert.Same(first.Owner, second.Owner);
      Assert.Same(second, ((IDock)second.Owner!).ActiveDockable);
      Assert.False(viewModel.Documents.Documents[0].IsShown);
      Assert.True(viewModel.Documents.Documents[1].IsShown);
      Assert.True(IsShown(window, "ResultsPanel"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task OpenBeside_DocumentAlreadyOpenInTheMainPane_MovesItsTabAndKeepsItsView()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      DocumentViewModel second = viewModel.Documents.Documents[1];
      DocumentTab tab = TabOf(window, second);
      Control view = tab.View;
      PdfPageView page = Find<PdfPageView>(window, "PageView");

      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => DocumentAreas(window).Count == 2);

      ScriniumDockFactory factory = Factory(window);
      Assert.Same(tab, TabOf(window, second));
      Assert.NotSame(factory.Documents, tab.Owner);
      Assert.Same(view, tab.View);
      Assert.Equal(2, viewModel.Documents.Documents.Count);
      await WaitForAsync(() => page.IsEffectivelyVisible && TopLevel.GetTopLevel(view) == window);
      Assert.True(second.IsShown);
      Assert.True(viewModel.Documents.Documents[0].IsShown);
      Assert.Equal(2, viewModel.Documents.ShownDocumentCount);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task NewWindow_Document_FloatsItsTabAndCtrlWThereClosesIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.NewWindow);
      Window floating = await FloatingWindowAsync(window);

      DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
      await WaitForAsync(() => document.IsShown && floating.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "ViewerPanel" && c.IsEffectivelyVisible));
      Assert.Single(DocumentAreas(window));
      Assert.Equal("Document 10423 · Scrinium", floating.Title);
      Assert.Same(window.Icon, floating.Icon);

      // Dock keeps the title in step with the tab; the app's name stays on it.
      TabOf(window, document).Title = "Renamed";
      Dispatcher.UIThread.RunJobs();
      Assert.Equal("Renamed · Scrinium", floating.Title);

      // Only the press: the window closes with its last tab, before a release could reach it.
      floating.KeyPress(Key.W, RawInputModifiers.Control, PhysicalKey.W, null);
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 0);
      Assert.Empty(FloatingWindows(window));
      Assert.True(viewModel.Documents.IsSearchActive);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task NewWindow_MoveToMainWindowFromItsMenu_ComesBackToTheMainPaneWithTheSameView()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.NewWindow);
      Window floating = await FloatingWindowAsync(window);
      DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
      DocumentTab tab = TabOf(window, document);
      Control view = tab.View;
      Assert.Equal(TabLocation.FloatingWindow, window.DockSync?.LocationOf(tab));

      ChooseFromTabMenu(floating, TabItemIn(floating, document), "TabMenuMoveToMainWindow");
      await WaitForAsync(() => FloatingWindows(window).Count == 0 && IsShown(window, "ViewerPanel"));

      Assert.Same(Factory(window).Documents, tab.Owner);
      Assert.Same(view, tab.View);
      Assert.Same(window, TopLevel.GetTopLevel(view));
      Assert.True(document.IsShown);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Escape_InAFloatingDocument_ActivatesTheSearchInTheMainWindow()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.NewWindow);
      Window floating = await FloatingWindowAsync(window);
      await WaitForAsync(() => floating.FocusManager?.GetFocusedElement() is DockPanel { Name: "ViewerPanel" });

      floating.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      floating.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      await WaitForAsync(() => viewModel.Documents.IsSearchActive);

      Assert.True(SearchTabItem(window).IsActive);
      Assert.Single(viewModel.Documents.Documents);
      await WaitForAsync(() => window.IsActive);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CtrlEnterOnAResult_OpensItBeside()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    AnswerSearchWith(apiClient, new SearchHit(bundles[0], bundles[0], 1, 10423));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Click(window, ResultRow(window, 0));

      PressCtrl(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));

      Assert.Same(window.DockSync?.BesideDock, TabOf(window, viewModel.Documents.Documents[0]).Owner);
      Assert.True(IsShown(window, "ResultsPanel"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task MiddleClickOnAResult_OpensItBeside()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    AnswerSearchWith(apiClient, new SearchHit(bundles[0], bundles[0], 1, 10423));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Control row = ResultRow(window, 0);
      Point center = row.TranslatePoint(new Point(24, row.Bounds.Height / 2), window) ?? throw new InvalidOperationException("No row.");

      window.MouseDown(center, MouseButton.Middle);
      window.MouseUp(center, MouseButton.Middle);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));

      Assert.Same(window.DockSync?.BesideDock, TabOf(window, viewModel.Documents.Documents[0]).Owner);
    }
    finally
    {
      window.Close();
    }
  }

  // New window first: once a beside pane is open, the search is narrow and has no preview.
  [AvaloniaFact]
  public async Task PreviewButtons_NewWindowAndOpenBeside_AreEnabledAndPlaceTheDocument()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    AnswerSearchWith(apiClient, new SearchHit(bundles[0], bundles[0], 1, 10423), new SearchHit(bundles[1], bundles[1], 1, 10431));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 2);
      Click(window, ResultRow(window, 0));
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      Click(window, Find<Button>(window, "PreviewNewWindowButton"));
      await FloatingWindowAsync(window);
      Assert.Equal(TabLocation.FloatingWindow, window.DockSync?.LocationOf(TabOf(window, viewModel.Documents.Documents[0])));

      viewModel.Documents.ActivateSearch();
      ClickNearLeft(window, ResultRow(window, 1));
      await WaitForAsync(() => viewModel.Search.Preview.BundleId == bundles[1] && !viewModel.Search.Preview.IsLoading);
      Click(window, Find<Button>(window, "PreviewOpenBesideButton"));
      await WaitForAsync(() => DocumentAreas(window).Count == 2);
      Assert.Same(window.DockSync?.BesideDock, TabOf(window, viewModel.Documents.Documents[1]).Owner);
    }
    finally
    {
      window.Close();
    }
  }

  // UI-19: beside a document, the search is narrow: no preview, the filter panel over the results,
  // and a click on a result shows it in the beside pane.
  [AvaloniaFact]
  public async Task NarrowSearch_ClickOnResults_ShowsEachBesideAndTheResultsKeepTheFocus()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431, 10440);
    AnswerSearchWith(apiClient, [.. bundles.Select((b, i) => new SearchHit(b, b, 1, 10423 + i))]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);
      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.Beside);
      viewModel.Documents.ActivateSearch();
      await WaitForAsync(() => viewModel.IsSearchNarrow && IsShown(window, "ResultsList"));
      Assert.False(Find<Control>(window, "PreviewArea").IsVisible);

      ClickNearLeft(window, ResultRow(window, 1));
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 2);
      DocumentViewModel second = viewModel.Documents.Documents[1];
      Assert.Same(second, window.DockSync?.BesideDock?.ActiveDockable is DocumentTab tab ? tab.Document : null);
      Assert.True(viewModel.Documents.IsSearchActive);
      Assert.False(viewModel.Search.Preview.IsOpen);
      Assert.True(Find<ListBox>(window, "ResultsList").IsKeyboardFocusWithin);

      // The next result replaces the unused preview; the document opened on purpose stays.
      window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
      window.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
      await WaitForAsync(() => viewModel.Documents.Documents.Any(d => d.BundleId == bundles[2]));

      Assert.Equal([bundles[0], bundles[2]], viewModel.Documents.Documents.Select(d => d.BundleId));
      Assert.True(viewModel.Documents.IsSearchActive);
    }
    finally
    {
      window.Close();
    }
  }

  // Wide enough that the search beside the document is over 640 px: the beside pane still shows the selected result.
  [AvaloniaFact]
  public async Task NarrowSearch_WideWindowWithABesidePane_IsNarrowUntilThePaneCloses()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    AnswerSearchWith(apiClient, [new SearchHit(bundles[0], bundles[0], 1, 10423)]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      window.Width = 2200;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.Beside);
      viewModel.Documents.ActivateSearch();
      global::Scrinium.Desktop.Views.Search.SearchView search = window.GetVisualDescendants().OfType<global::Scrinium.Desktop.Views.Search.SearchView>().Single();
      await WaitForAsync(() => viewModel.IsSearchNarrow && IsShown(window, "ResultsList"));

      Assert.True(search.Bounds.Width >= global::Scrinium.Desktop.Views.Search.SearchView.NarrowWidth, $"The search is wide ({search.Bounds.Width}).");
      Assert.True(search.IsNarrow);
      Assert.False(Find<Control>(window, "PreviewArea").IsVisible);

      viewModel.Documents.Close(viewModel.Documents.Documents[0]);
      await WaitForAsync(() => !viewModel.IsSearchNarrow);

      Assert.False(search.IsNarrow);
      Assert.True(Find<Control>(window, "PreviewArea").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task NarrowSearch_FiltersButton_OpensThePanelOverTheResultsAndWideAgainRestoresIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    AnswerSearchWith(apiClient, new SearchHit(bundles[0], bundles[0], 1, 10423));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), pinFilters: true);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Assert.True(viewModel.Search.Filters.Panel.IsDocked);

      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.Beside);
      viewModel.Documents.ActivateSearch();
      await WaitForAsync(() => viewModel.IsSearchNarrow && IsShown(window, "ResultsList"));
      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
      Assert.False(IsShown(window, "FiltersPanel"));

      Click(window, Find<ToggleButton>(window, "FiltersButton"));
      await WaitForAsync(() => IsShown(window, "FiltersPanel"));

      Control panel = Find<Control>(window, "FiltersPanel");
      ListBox results = Find<ListBox>(window, "ResultsList");
      Assert.True(results.Bounds.Width > panel.Bounds.Width, "The results keep their width under the panel.");
      Assert.Equal(LeftOf(window, Find<Control>(window, "SearchArea")), LeftOf(window, panel));
      string path = ViewCapture.SavePng(window, "side-by-side-narrow-filters");
      Assert.True(new FileInfo(path).Length > 0);

      Click(window, Find<ToggleButton>(window, "FiltersButton"));
      Click(window, CloseButton(TabItem(window, viewModel.Documents.Documents[0])));
      await WaitForAsync(() => !viewModel.IsSearchNarrow);

      Assert.True(viewModel.Search.Filters.Panel.IsDocked);
      Assert.True(Find<Control>(window, "PreviewArea").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TabDraggedOntoTheOtherPane_MovesBetweenPanes()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));
      ScriniumDockFactory factory = Factory(window);
      DocumentViewModel first = viewModel.Documents.Documents[0];
      IDock beside = window.DockSync?.BesideDock ?? throw new InvalidOperationException("No beside pane.");
      DocumentControl right = DocumentAreas(window).Single(a => a.DataContext == beside);

      Point centre = right.TranslatePoint(new Point(right.Bounds.Width / 2, right.Bounds.Height / 2), window) ?? throw new InvalidOperationException("No pane.");
      DragTo(window, TabItem(window, first), centre);
      await WaitForAsync(() => ReferenceEquals(TabOf(window, first).Owner, beside));

      Assert.Equal(2, beside.VisibleDockables?.Count);
      Assert.Same(factory.Search, Assert.Single(factory.Documents.VisibleDockables ?? []));
      Assert.Equal(2, viewModel.Documents.Documents.Count);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TabMenu_EachEntry_DoesWhatItSays()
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

      ScriniumDockFactory factory = Factory(window);
      DocumentViewModel first = viewModel.Documents.Documents[0];
      DocumentViewModel second = viewModel.Documents.Documents[1];
      DocumentViewModel third = viewModel.Documents.Documents[2];

      Assert.Equal(["Move beside", "Move to new window", "Close", "Close others"], TabMenuHeaders(window, TabItem(window, first)));
      ChooseFromTabMenu(window, TabItem(window, first), "TabMenuMoveBeside");
      await WaitForAsync(() => DocumentAreas(window).Count == 2);
      Assert.Equal(TabLocation.BesidePane, window.DockSync?.LocationOf(TabOf(window, first)));

      Assert.Equal(["Move to the main pane", "Move to new window", "Close", "Close others"], TabMenuHeaders(window, TabItem(window, first)));
      ChooseFromTabMenu(window, TabItem(window, first), "TabMenuMoveToMainPane");
      await WaitForAsync(() => DocumentAreas(window).Count == 1);
      Assert.Same(factory.Documents, TabOf(window, first).Owner);

      ChooseFromTabMenu(window, TabItem(window, second), "TabMenuMoveToNewWindow");
      await FloatingWindowAsync(window);
      Assert.Equal(TabLocation.FloatingWindow, window.DockSync?.LocationOf(TabOf(window, second)));

      ChooseFromTabMenu(window, TabItem(window, third), "TabMenuClose");
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 2);
      Assert.DoesNotContain(third, viewModel.Documents.Documents);

      ChooseFromTabMenu(window, TabItem(window, first), "TabMenuCloseOthers");
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 1);
      Assert.Same(first, viewModel.Documents.Documents[0]);
      Assert.Empty(FloatingWindows(window));
      Assert.Equal(2, TabItems(window).Count);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TabMenu_OnTheSearchTab_DoesNotOpen()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      DocumentTabStripItem search = SearchTabItem(window);

      RightClick(window, search);

      Assert.False(search.DocumentContextMenu?.IsOpen ?? false);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task LinkPages_TwoDocumentsSideBySide_RealKeysInOnePaneFlipBoth()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));
      DocumentViewModel left = viewModel.Documents.Documents[0];
      DocumentViewModel right = viewModel.Documents.Documents[1];
      List<ToggleButton> toggles = LinkToggles(window);
      Assert.Equal(2, toggles.Count);
      Assert.All(toggles, t => Assert.True(t.IsEffectivelyVisible));

      // Each click lands in its own pane; the first one also activates the left document, and the
      // toggle still takes the click.
      foreach (ToggleButton toggle in toggles)
      {
        Click(window, toggle);
      }

      Assert.True(left.IsPageLinked);
      Assert.True(right.IsPageLinked);
      // The focus stays on the toggle just clicked, inside the right document's view: its keys flip it.
      await WaitForAsync(() => TabOf(window, right).View.IsKeyboardFocusWithin);

      window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
      window.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
      await WaitForAsync(() => right.CurrentIndex == 1 && left.CurrentIndex == 1 && !left.IsLoading && !right.IsLoading);

      Assert.Equal(["2", "2"], window.GetVisualDescendants().OfType<TextBox>().Where(b => b.Name == "PageBox" && b.IsEffectivelyVisible).Select(b => b.Text));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task LinkPages_OnlyOneDocumentShown_ToggleIsHidden()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);

      Assert.Equal(1, viewModel.Documents.ShownDocumentCount);
      Assert.DoesNotContain(LinkToggles(window), t => t.IsEffectivelyVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_TwoDocumentsSideBySideLinked_SavesLightAndDarkPngs()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    byte[] thumbnail = TestImages.Png(Colors.LightSteelBlue, 30, 42);
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(thumbnail);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));
      foreach (DocumentViewModel document in viewModel.Documents.Documents)
      {
        document.IsPageLinked = true;
      }

      await WaitForAsync(() => viewModel.Documents.Documents.All(d => d.Thumbnails.All(t => t.Image is not null)));
      string light = ViewCapture.SavePng(window, "side-by-side-light");

      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "side-by-side-dark");

      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  private static readonly string[] CompactTools = ["StripToggle", "ZoomBox", "LinkPagesButton", "FindRowButton", "MoreToolsButton"];

  private static readonly string[] TightTools = ["StripToggle", "PageBox", "NextPageButton", "LinkPagesButton", "FindRowButton", "MoreToolsButton"];

  // Each named control of the view is shown and ends inside the view's width.
  private static void AssertFullyInside(Control view, string[] names)
  {
    Dispatcher.UIThread.RunJobs();
    foreach (string name in names)
    {
      Control tool = view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
      double toolRight = tool.TranslatePoint(new Point(tool.Bounds.Width, 0), view)?.X ?? double.MaxValue;
      Assert.True(tool.IsEffectivelyVisible && toolRight <= view.Bounds.Width, $"{name} is fully inside the pane (right {toolRight}, pane {view.Bounds.Width}).");
    }
  }

  // A real click in the middle of a menu entry, inside the popup that shows it.
  private static void ClickInItsPopup(Control entry)
  {
    Dispatcher.UIThread.RunJobs();
    TopLevel popup = TopLevel.GetTopLevel(entry) ?? throw new InvalidOperationException("The menu isn't shown.");
    Point centre = entry.TranslatePoint(new Point(entry.Bounds.Width / 2, entry.Bounds.Height / 2), popup) ?? throw new InvalidOperationException("No entry.");
    popup.MouseDown(centre, MouseButton.Left);
    popup.MouseUp(centre, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }

  private static List<ToggleButton> LinkToggles(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. window.GetVisualDescendants().OfType<ToggleButton>().Where(t => t.Name == "LinkPagesButton" && t.IsAttachedToVisualTree())];
  }

  private static DocumentTabStripItem TabItemIn(Window window, DocumentViewModel document)
  {
    Dispatcher.UIThread.RunJobs();
    return window.GetVisualDescendants().OfType<DocumentTabStripItem>().Single(t => t.DataContext is DocumentTab tab && ReferenceEquals(tab.Document, document));
  }
  // A real click near the control's left edge (on a result row, its thumbnail, past the check box).
  // A real click near the control's left edge.
  private static void ClickNearLeft(Window window, Control control)
  {
    Dispatcher.UIThread.RunJobs();
    Point point = control.TranslatePoint(new Point(Math.Min(80, control.Bounds.Width / 2), control.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The control is not in the window.");
    window.MouseDown(point, MouseButton.Left);
    window.MouseUp(point, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }

  // A real right click on the control.
  private static void RightClick(Window window, Control control)
  {
    Dispatcher.UIThread.RunJobs();
    Point center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The control is not in the window.");
    window.MouseDown(center, MouseButton.Right);
    window.MouseUp(center, MouseButton.Right);
    Dispatcher.UIThread.RunJobs();
  }

  // Opens a tab's menu with a real right click and returns its entries' texts; the menu is closed again.
  private static List<string?> TabMenuHeaders(Window window, DocumentTabStripItem tab)
  {
    ContextMenu menu = OpenTabMenu(window, tab);
    List<string?> headers = [.. menu.Items.OfType<MenuItem>().Select(i => i.Header as string)];
    menu.Close();
    Dispatcher.UIThread.RunJobs();
    return headers;
  }

  // Opens a tab's menu with a real right click and clicks one of its entries with a real click.
  private static void ChooseFromTabMenu(Window window, DocumentTabStripItem tab, string name)
  {
    ContextMenu menu = OpenTabMenu(window, tab);
    MenuItem item = menu.Items.OfType<MenuItem>().Single(i => i.Name == name);
    TopLevel popup = TopLevel.GetTopLevel(item) ?? throw new InvalidOperationException("The menu isn't shown.");
    Point center = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), popup)
      ?? throw new InvalidOperationException("The entry is not in the menu.");
    popup.MouseDown(center, MouseButton.Left);
    popup.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }

  private static ContextMenu OpenTabMenu(Window window, DocumentTabStripItem tab)
  {
    RightClick(window, tab);
    ContextMenu menu = tab.DocumentContextMenu ?? throw new InvalidOperationException("The tab has no menu.");
    Assert.IsType<DocumentTabMenu>(menu);
    Assert.True(menu.IsOpen, "The tab menu did not open.");
    return menu;
  }

  // The click activates the tab while × is pressed; the focus waits for the release, so one click closes it.
  [AvaloniaFact]
  public async Task TabCloseButton_InactiveTabInTheOtherPane_ClosesItWithOneClick()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));
      DocumentViewModel left = viewModel.Documents.Documents[0];
      Click(window, TabItem(window, left));
      await WaitForAsync(() => viewModel.Documents.ActiveDocument == left);

      Click(window, CloseButton(TabItem(window, viewModel.Documents.Documents[1])));
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 1 && DocumentAreas(window).Count == 1);

      Assert.Same(left, viewModel.Documents.ActiveDocument);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CompactToolbar_SideBySide_CtrlFOpensTheFindRowAndMoreRotates()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      Assert.False(((global::Scrinium.Desktop.Views.Documents.DocumentTabView)TabOf(window, viewModel.Documents.Documents[0]).View).IsCompact);

      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));
      DocumentViewModel right = viewModel.Documents.Documents[1];
      global::Scrinium.Desktop.Views.Documents.DocumentTabView view = (global::Scrinium.Desktop.Views.Documents.DocumentTabView)TabOf(window, right).View;
      await WaitForAsync(() => view.IsCompact && view.IsKeyboardFocusWithin);
      Assert.False(view.IsTight);
      Control InView(string name) => view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
      Assert.False(InView("FindInDocumentBox").IsEffectivelyVisible);
      Assert.False(InView("RotateButton").IsEffectivelyVisible);
      Assert.False(InView("ZoomInButton").IsEffectivelyVisible);
      AssertFullyInside(view, CompactTools);

      PressCtrl(window, Key.F, PhysicalKey.F);
      await WaitForAsync(() => InView("FindInDocumentBox").IsKeyboardFocusWithin);
      Assert.True(InView("FindInDocumentBox").IsEffectivelyVisible);
      string path = ViewCapture.SavePng(window, "side-by-side-compact-find");
      Assert.True(new FileInfo(path).Length > 0);

      // Escape in the empty find box closes the row again.
      window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      await WaitForAsync(() => !InView("FindInDocumentBox").IsEffectivelyVisible);

      Click(window, InView("MoreToolsButton"));
      MenuItem rotate = ((Button)InView("MoreToolsButton")).Flyout is MenuFlyout flyout
        ? flyout.Items.OfType<MenuItem>().Single(i => i.Name == "MoreRotateItem")
        : throw new InvalidOperationException("No More menu.");
      TopLevel popup = TopLevel.GetTopLevel(rotate) ?? throw new InvalidOperationException("The menu isn't shown.");
      Point centre = rotate.TranslatePoint(new Point(rotate.Bounds.Width / 2, rotate.Bounds.Height / 2), popup) ?? throw new InvalidOperationException("No entry.");
      popup.MouseDown(centre, MouseButton.Left);
      popup.MouseUp(centre, MouseButton.Left);
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(90, right.Rotation);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TightToolbar_SplitPaneNarrowerThan440_ZoomMovesIntoMore()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      // Since the uploads pane went (UI-20), a split at the window's minimum width leaves each pane
      // about 510 px; a narrower window gives the panes under 440 px, as a dragged splitter does.
      window.MinWidth = 0;
      window.Width = 900;
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));
      DocumentViewModel right = viewModel.Documents.Documents[1];
      global::Scrinium.Desktop.Views.Documents.DocumentTabView view = (global::Scrinium.Desktop.Views.Documents.DocumentTabView)TabOf(window, right).View;
      await WaitForAsync(() => view.IsTight && view.IsKeyboardFocusWithin);
      Control InView(string name) => view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);

      Assert.False(InView("ZoomBox").IsEffectivelyVisible);
      AssertFullyInside(view, TightTools);
      string path = ViewCapture.SavePng(window, "side-by-side-tight");
      Assert.True(new FileInfo(path).Length > 0);

      Click(window, InView("MoreToolsButton"));
      MenuItem zoom = ((Button)InView("MoreToolsButton")).Flyout is MenuFlyout flyout
        ? flyout.Items.OfType<MenuItem>().Single(i => i.Name == "MoreZoomItem")
        : throw new InvalidOperationException("No More menu.");
      Assert.True(zoom.IsVisible);
      ClickInItsPopup(zoom);
      await WaitForAsync(() => zoom.IsSubMenuOpen);
      MenuItem fitPage = zoom.Items.OfType<MenuItem>().Single(i => Equals(i.Header, ZoomOption.FitPage.Label));
      Assert.Contains(zoom.Items.OfType<MenuItem>(), i => Equals(i.Header, ZoomOption.FitWidth.Label) && i.IsChecked);
      ClickInItsPopup(fitPage);

      Assert.Equal(ZoomOption.FitPage, right.Zoom);
    }
    finally
    {
      window.Close();
    }
  }

  [Theory]
  [InlineData(0, false)]
  [InlineData(350, true)]
  [InlineData(439, true)]
  [InlineData(440, false)]
  [InlineData(520, false)]
  public void IsTightWidth_Width_IsTightBelow440(double width, bool expected)
  {
    Assert.Equal(expected, global::Scrinium.Desktop.Views.Documents.DocumentTabView.IsTightWidth(width));
  }

  [Theory]
  [InlineData(0, false)]
  [InlineData(520, true)]
  [InlineData(899, true)]
  [InlineData(900, false)]
  [InlineData(1300, false)]
  public void IsCompactWidth_Width_IsCompactBelow900(double width, bool expected)
  {
    Assert.Equal(expected, global::Scrinium.Desktop.Views.Documents.DocumentTabView.IsCompactWidth(width));
  }

  [Theory]
  [InlineData(0, false)]
  [InlineData(520, true)]
  [InlineData(639, true)]
  [InlineData(640, false)]
  [InlineData(706, false)]
  public void IsNarrowWidth_Width_IsNarrowBelow640(double width, bool expected)
  {
    Assert.Equal(expected, global::Scrinium.Desktop.Views.Search.SearchView.IsNarrowWidth(width));
  }

  [Theory]
  [InlineData(0, true, false)]
  [InlineData(1300, false, false)]
  [InlineData(706, false, false)]
  [InlineData(520, false, true)]
  [InlineData(680, true, true)]
  [InlineData(1300, true, true)]
  public void IsNarrowLayout_WidthAndBesidePane_IsNarrowBesideADocumentOrBelow640(double width, bool hasBesidePane, bool expected)
  {
    Assert.Equal(expected, global::Scrinium.Desktop.Views.Search.SearchView.IsNarrowLayout(width, hasBesidePane));
  }

  private static double LeftOf(Window window, Control control) =>
    control.TranslatePoint(default, window)?.X ?? throw new InvalidOperationException("The control is not in the window.");

  private static ScriniumDockFactory Factory(MainWindow window) =>
    window.DockFactory ?? throw new InvalidOperationException("No dock.");

  private static DocumentTab TabOf(MainWindow window, DocumentViewModel document) =>
    window.DockSync?.TabOf(document) ?? throw new InvalidOperationException("No tab.");

  // The floating window Dock opened (a HostWindow), once it is shown.
  private static async Task<Window> FloatingWindowAsync(MainWindow window)
  {
    await WaitForAsync(() => FloatingWindows(window).Count > 0);
    return FloatingWindows(window)[0];
  }

  private static List<HostWindow> FloatingWindows(MainWindow window)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. Factory(window).HostWindows.OfType<HostWindow>().Where(w => w.IsVisible)];
  }
}