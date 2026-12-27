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
using Material.Icons;
using Material.Icons.Avalonia;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// UI-30: the list, the table and the grid over one result set, driven with real clicks and keys.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task ResultViewButtons_Clicked_ShowThatViewAndKeepTheSelection()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    AnswerAnyBundle(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);
      viewModel.Search.SelectedResult = viewModel.Search.Results[1];

      Click(window, Find<RadioButton>(window, "TableViewButton"));
      Assert.Equal(ResultView.Table, viewModel.Search.ResultView);
      Assert.Equal((false, true, false), VisibleViews(window));
      Assert.Equal(1, Find<ListBox>(window, "ResultsTable").SelectedIndex);

      Click(window, Find<RadioButton>(window, "GridViewButton"));
      Assert.Equal(ResultView.Grid, viewModel.Search.ResultView);
      Assert.Equal((false, false, true), VisibleViews(window));
      Assert.Equal(1, Find<ListBox>(window, "ResultsGrid").SelectedIndex);
      Assert.True(Find<RadioButton>(window, "GridViewButton").IsChecked);

      Click(window, Find<RadioButton>(window, "ListViewButton"));
      Assert.Equal((true, false, false), VisibleViews(window));
      Assert.Equal(1, Find<ListBox>(window, "ResultsList").SelectedIndex);
      Assert.Equal("Table view", AutomationProperties.GetName(Find<RadioButton>(window, "TableViewButton")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultViewButtons_MinimumWidth_StayOnScreen()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      window.Width = 1100;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);

      foreach (string name in new[] { "ListViewButton", "TableViewButton", "GridViewButton", "SortBox" })
      {
        Control control = Find<Control>(window, name);
        Assert.True(control.IsEffectivelyVisible, name);
        Point right = control.TranslatePoint(new Point(control.Bounds.Width, 0), window) ?? throw new InvalidOperationException(name);
        Assert.True(right.X <= window.Bounds.Width, name + " runs off the window.");
      }
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TitleHeader_ClickedTwice_SortsAToZThenZToAAndTheArrowFollows()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Table);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);
      Button title = Find<Button>(window, "SortByTitleHeader");
      Assert.Equal("Sort by title", AutomationProperties.GetName(title));
      Assert.Equal((false, false), Arrows(title));

      Click(window, title);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), SearchSort.TitleAscending, 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal("Sort by title, sorted A to Z", AutomationProperties.GetName(title));
      Assert.Equal((true, false), Arrows(title));
      Assert.Equal("Title", ((SearchSortFieldOption?)Find<ComboBox>(window, "SortBox").SelectedItem)?.Label);

      Click(window, title);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), SearchSort.TitleDescending, 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal("Sort by title, sorted Z to A", AutomationProperties.GetName(title));
      Assert.Equal((false, true), Arrows(title));
      Assert.Equal((false, false), Arrows(Find<Button>(window, "SortByUploadedHeader")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TableHeader_DocumentType_IsNotASortButton()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 1, count: 1);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Table);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);

      Border header = Find<Border>(window, "ResultsTableHeader");
      Assert.IsType<TextBlock>(Find<Control>(window, "DocumentTypeHeader"));
      Assert.Equal(
        ["SortByTypeHeader", "SortByNumberHeader", "SortByTitleHeader", "SortByPagesHeader", "SortByAuthorHeader", "SortByUploadedHeader"],
        header.GetVisualDescendants().OfType<Button>().Where(b => b.IsVisible).Select(b => b.Name).ToList());
      Assert.All(["StatusHeader", "AssignedToHeader", "SortByDueHeader", "SortByDocumentDateHeader"], name => Assert.False(Find<Control>(window, name).IsVisible));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TableColumns_HeaderAndRows_LineUpAndNarrowHidesAuthorThenDocumentType()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient,
      FactsHit(10423, 1, "Lease.pdf", null) with { BundleId = bundleId, SheetId = bundleId, FileAuthor = "Alex Morgan", PageCount = 12, DocumentType = new HitDocumentType(Guid.NewGuid(), "Contract") },
      FactsHit(10431, 1, "Invoice.pdf", null) with { PageCount = 1 });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Table);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 2);
      Control row = ResultIn(window, "ResultsTable", 0);

      (string Header, string Cell)[] columns =
      [
        ("SortByTypeHeader", "TableTypeCell"),
        ("SortByNumberHeader", "TableNumberCell"),
        ("DocumentTypeHeader", "TableDocumentTypeCell"),
        ("SortByPagesHeader", "TablePagesCell"),
        ("SortByAuthorHeader", "TableAuthorCell"),
        ("SortByUploadedHeader", "TableUploadedCell"),
      ];
      foreach ((string headerName, string cellName) in columns)
      {
        Control header = Find<Control>(window, headerName);
        // A value that filters when clicked (UI-46) is a button inside the cell.
        Control cell = Named(row, cellName);
        cell = cell.FindAncestorOfType<Button>() is { } link && link.Classes.Contains("valueLink") ? (Control)(link.GetVisualParent() ?? cell) : cell;
        Assert.True(Math.Abs(LeftOf(header, window) - LeftOf(cell, window)) <= 1, headerName + " and " + cellName + " start apart.");
        Assert.True(Math.Abs(header.Bounds.Width - cell.Bounds.Width) <= 1, headerName + " and " + cellName + " differ in width.");
      }

      Assert.True(Math.Abs(LeftOf(Find<Control>(window, "SortByTitleHeader"), window) - LeftOf(Named(row, "TableTitleCell"), window)) <= 1);
      Assert.True(Math.Abs(LeftOf(Find<Control>(window, "TagsHeader"), window) - LeftOf(Named(row, "TableTagsCell"), window)) <= 1);
      Assert.Equal("12", ((TextBlock)Named(row, "TablePagesCell")).Text);
      Assert.Equal("Alex Morgan", ((TextBlock)Named(row, "TableAuthorCell")).Text);
      Assert.Equal("Contract", ((TextBlock)Named(row, "TableDocumentTypeCell")).Text);

      // The filters take no width (UI-44), so at the window's minimum width only Author gives way to keep Title's room (UI-47).
      window.Width = 1150;
      Dispatcher.UIThread.RunJobs();
      Assert.True(Find<Control>(window, "SortByAuthorHeader").IsEffectivelyVisible);
      window.Width = 1100;
      Dispatcher.UIThread.RunJobs();
      Assert.False(Find<Control>(window, "SortByAuthorHeader").IsEffectivelyVisible);
      Assert.True(Find<Control>(window, "TagsHeader").IsEffectivelyVisible);

      // With the preview open beside the table, Tags gives way too.
      window.Width = 1250;
      Click(window, Named(row, "TableTitle"));
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);
      Assert.False(Find<Control>(window, "SortByAuthorHeader").IsEffectivelyVisible);
      Assert.False(Named(ResultIn(window, "ResultsTable", 0), "TableAuthorCell").IsEffectivelyVisible);
      Assert.False(Find<Control>(window, "TagsHeader").IsEffectivelyVisible);
      Assert.False(Named(ResultIn(window, "ResultsTable", 0), "TableTagsCell").IsEffectivelyVisible);
      Assert.True(Find<Control>(window, "DocumentTypeHeader").IsEffectivelyVisible);

      // At the minimum width, Document type gives way too.
      window.Width = 1100;
      Dispatcher.UIThread.RunJobs();
      Assert.False(Find<Control>(window, "DocumentTypeHeader").IsEffectivelyVisible);
      Assert.False(Named(ResultIn(window, "ResultsTable", 0), "TableDocumentTypeCell").IsEffectivelyVisible);
      Assert.True(Find<Control>(window, "SortByPagesHeader").IsEffectivelyVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TableRow_CheckBoxClickAndEnter_TicksTheRowThenOpensIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    AnswerSearchWith(apiClient, new SearchHit(bundles[0], bundles[0], 1, 10423), new SearchHit(bundles[1], bundles[1], 1, 10431));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Table);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 2);

      Click(window, Named(ResultIn(window, "ResultsTable", 1), "ResultSelectBox"));
      Assert.True(viewModel.Search.Results[1].IsSelected);
      Assert.Null(viewModel.Search.SelectedResult);

      Click(window, Named(ResultIn(window, "ResultsTable", 0), "TableTitle"));
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => IsDocumentShown(viewModel));

      Assert.Equal(bundles[0], viewModel.Documents.Documents.Single().BundleId);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TableRow_CtrlEnterAndMiddleClick_OpenBeside()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    AnswerSearchWith(apiClient, new SearchHit(bundles[0], bundles[0], 1, 10423), new SearchHit(bundles[1], bundles[1], 1, 10431));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Table);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 2);
      Control title = Named(ResultIn(window, "ResultsTable", 0), "TableTitle");
      Point center = title.TranslatePoint(new Point(20, title.Bounds.Height / 2), window) ?? throw new InvalidOperationException("No row.");

      window.MouseDown(center, MouseButton.Middle);
      window.MouseUp(center, MouseButton.Middle);
      await WaitForAsync(() => DocumentAreas(window).Count == 2 && IsDocumentShown(viewModel));
      Assert.Same(window.DockSync?.BesideDock, TabOf(window, viewModel.Documents.Documents[0]).Owner);

      viewModel.Documents.ActivateSearch();
      Dispatcher.UIThread.RunJobs();
      Click(window, Named(ResultIn(window, "ResultsTable", 1), "TableTitle"));
      PressKey(window, Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control);
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 2);

      Assert.Equal(bundles[1], viewModel.Documents.Documents[1].BundleId);
      Assert.Same(window.DockSync?.BesideDock, TabOf(window, viewModel.Documents.Documents[1]).Owner);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Grid_TwoHundredResults_RealizesOnlyTheRowsOnScreenAndLoadsTheirThumbnails()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 200, count: 50);
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(TestImages.Png(Colors.LightSteelBlue, 30, 42));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Grid);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 50);
      await viewModel.Search.Thumbnails.WhenIdleAsync();
      Dispatcher.UIThread.RunJobs();

      (VirtualizingTilePanel panel, ScrollViewer scroll) = GridParts(window);
      Point origin = panel.TranslatePoint(default, scroll) ?? throw new InvalidOperationException("The panel is not in the list.");
      (int start, int end) = panel.Layout.RealizedRange(-origin.Y, scroll.Viewport.Height, 50);

      Assert.True(panel.Layout.Columns > 1);
      Assert.Equal(Enumerable.Range(start, end - start), panel.RealizedIndexes);
      Assert.True(end < 50, "Every loaded result has a tile.");
      Assert.All(viewModel.Search.Results.Take(end), r => Assert.NotNull(r.Image));
      Assert.All(viewModel.Search.Results.Skip(end + panel.Layout.Columns), r => Assert.Null(r.Image));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Grid_ArrowKeysEnterAndEnd_MoveByTileAndRowOpenAndLoadMore()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 200, count: 50);
    AnswerAnyBundle(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Grid);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 50);
      ListBox grid = Find<ListBox>(window, "ResultsGrid");

      Click(window, ResultIn(window, "ResultsGrid", 0));
      Assert.Equal(0, grid.SelectedIndex);

      PressKey(window, Key.Right, PhysicalKey.ArrowRight);
      Assert.Equal(1, grid.SelectedIndex);
      await WaitForAsync(() => viewModel.Search.Preview.BundleId == viewModel.Search.Results[1].BundleId);

      // The preview has opened beside the grid, so the columns are counted now.
      int columns = GridParts(window).Panel.Layout.Columns;
      Assert.True(columns > 1);

      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      Assert.Equal(1 + columns, grid.SelectedIndex);
      PressKey(window, Key.Left, PhysicalKey.ArrowLeft);
      Assert.Equal(columns, grid.SelectedIndex);
      PressKey(window, Key.Up, PhysicalKey.ArrowUp);
      Assert.Equal(0, grid.SelectedIndex);
      await WaitForAsync(() => viewModel.Search.Preview.BundleId == viewModel.Search.Results[0].BundleId);

      PressKey(window, Key.End, PhysicalKey.End);
      Assert.Equal(49, grid.SelectedIndex);
      await WaitForAsync(() => viewModel.Search.Results.Count == 100);

      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => viewModel.Documents.Documents.Count == 1);
      Assert.Equal(viewModel.Search.Results[49].BundleId, viewModel.Documents.Documents[0].BundleId);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_TableAndGridWithPreview_SavesLightAndDarkPngs()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    HitDocumentType contract = new(Guid.NewGuid(), "Contract");
    HitDocumentType invoice = new(Guid.NewGuid(), "Invoice");
    AnswerSearchWith(apiClient,
      FactsHit(10423, 1, "Lease_14_Harbor_St.pdf", null) with { BundleId = bundleId, SheetId = bundleId, FileTitle = "Lease agreement, 14 Harbor Street", FileAuthor = "Alex Morgan", PageCount = 12, DocumentType = contract },
      FactsHit(10431, 1, "Invoice_INV-2207.pdf", null) with { FileAuthor = "Jordan Lee", PageCount = 2, DocumentType = invoice },
      FactsHit(10440, 1, "Scan-0042.tif", null) with { ContentType = "image/tiff", PageCount = 1 },
      FactsHit(10388, 1, "Insurance_2027.docx", null) with { ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document", FileTitle = "Insurance renewal 2027", PageCount = 6 },
      FactsHit(10390, 1, "Floor_plan.png", null) with { ContentType = "image/png", PageCount = 1 },
      FactsHit(10402, 1, "Meeting_notes.txt", null) with { ContentType = "text/plain", FileAuthor = "Sam Rivera", PageCount = 3 });
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(TestImages.Png(Colors.LightSteelBlue, 120, 160));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Table);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 6);
      Click(window, Named(ResultIn(window, "ResultsTable", 0), "TableTitle"));
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);
      List<string> paths = [ViewCapture.SavePng(window, "result-views-table-light")];
      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      paths.Add(ViewCapture.SavePng(window, "result-views-table-dark"));

      window.RequestedThemeVariant = ThemeVariant.Light;
      Click(window, Find<RadioButton>(window, "GridViewButton"));
      await viewModel.Search.Thumbnails.WhenIdleAsync();
      Dispatcher.UIThread.RunJobs();
      paths.Add(ViewCapture.SavePng(window, "result-views-grid-light"));
      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      paths.Add(ViewCapture.SavePng(window, "result-views-grid-dark"));

      window.RequestedThemeVariant = ThemeVariant.Light;
      Click(window, Find<RadioButton>(window, "TableViewButton"));
      window.Width = 1100;
      Dispatcher.UIThread.RunJobs();
      paths.Add(ViewCapture.SavePng(window, "result-views-table-1100"));

      Assert.All(paths, path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  // Which of the list, the table and the grid is on screen.
  private static (bool List, bool Table, bool Grid) VisibleViews(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return (
      Find<ListBox>(window, "ResultsList").IsEffectivelyVisible,
      Find<ListBox>(window, "ResultsTable").IsEffectivelyVisible,
      Find<ListBox>(window, "ResultsGrid").IsEffectivelyVisible);
  }

  // Whether the header shows its up and its down arrow.
  private static (bool Up, bool Down) Arrows(Button header)
  {
    Dispatcher.UIThread.RunJobs();
    List<MaterialIcon> icons = header.GetVisualDescendants().OfType<MaterialIcon>().ToList();
    return (
      icons.Single(i => i.Kind == MaterialIconKind.ArrowUp).IsVisible,
      icons.Single(i => i.Kind == MaterialIconKind.ArrowDown).IsVisible);
  }

  private static Control ResultIn(Window window, string listName, int index)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<ListBox>(window, listName).ContainerFromIndex(index)
      ?? throw new InvalidOperationException($"No container {index} in {listName}.");
  }

  // A control by name inside a row's template.
  private static Control Named(Control row, string name) =>
    row.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);

  private static double LeftOf(Control control, Window window) =>
    (control.TranslatePoint(default, window) ?? throw new InvalidOperationException(control.Name + " is not in the window.")).X;

  private static (VirtualizingTilePanel Panel, ScrollViewer Scroll) GridParts(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    ListBox grid = Find<ListBox>(window, "ResultsGrid");
    return (
      grid.ItemsPanelRoot as VirtualizingTilePanel ?? throw new InvalidOperationException("The grid has no tile panel."),
      grid.GetVisualDescendants().OfType<ScrollViewer>().First());
  }

  // Any bundle opens as a one-page document, for results with made-up ids.
  private static void AnswerAnyBundle(Mock<IScriniumApiClient> apiClient)
  {
    apiClient.Setup(c => c.GetBundleSheetsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => new BundleSheets(id, 1, [new BundleSheet(id, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
  }
}