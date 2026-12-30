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
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// UI-17: the search screen (filter panel, chips, sort, rows, preview), UI-15's syntax help and
// UI-10's on-screen thumbnails, driven with real clicks and keys.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task FileTypeCheckBox_TickedAfterResults_SearchesAgainAndShowsItsChip()
  {
    FakeTimeProvider clock = LocalClock();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), searchClock: clock, openFilters: true);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      Click(window, FileTypeCheckBox(window, "PDF"));
      clock.Advance(SearchViewModel.FilterDebounce);
      await viewModel.Search.PendingFilterApply;
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(
        c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.ContentTypes.Count == 1 && f.ContentTypes[0] == "application/pdf"), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
      Assert.True(Find<WrapPanel>(window, "FilterChipsRow").IsVisible);
      Assert.Contains("File: PDF", TextsIn(Find<ItemsControl>(window, "FilterChips")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task UploadedLast30DaysChip_Clicked_SearchesFromThirtyDaysAgoAndShowsItsChip()
  {
    FakeTimeProvider clock = LocalClock();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), searchClock: clock, openFilters: true);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      DateOnly today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
      // The chips sit below the panel's fold since file types became one column (POC-6).
      ToggleButton chip = Find<ToggleButton>(window, "UploadedLast30DaysChip");
      chip.BringIntoView();

      Click(window, chip);
      clock.Advance(SearchViewModel.FilterDebounce);
      await viewModel.Search.PendingFilterApply;
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      Assert.True(Find<ToggleButton>(window, "UploadedLast30DaysChip").IsChecked);
      Assert.Equal("Uploaded: 30 days", QuickText(window, "QuickDateFilter"));
      apiClient.Verify(
        c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.UploadedFrom == today.AddDays(-29) && f.UploadedTo == null), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FilterChipRemoveButton_Clicked_ClearsThatFilterAndSearchesAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      viewModel.Search.Filters.AddAuthorFilter("doe");
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Button remove = Find<ItemsControl>(window, "FilterChips").GetVisualDescendants().OfType<Button>()
        .Single(b => AutomationProperties.GetName(b) == "Remove filter Author: doe");
      Click(window, remove);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      Assert.Empty(viewModel.Search.Filters.SelectedAuthors);
      Assert.False(Find<WrapPanel>(window, "FilterChipsRow").IsVisible);
      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), SearchFilters.None, It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SortBox_ChangedAfterResults_SearchesAgainWithThatSort()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      ComboBox sort = Find<ComboBox>(window, "SortBox");
      Assert.Equal("Relevance", ((SearchSortFieldOption?)sort.SelectedItem)?.Label);

      sort.SelectedIndex = 1;
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), SearchSort.UploadedNewest, 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RefreshResultsButton_ClickedAfterResults_SearchesAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => !viewModel.Search.IsSearching);
      apiClient.Invocations.Clear();

      Click(window, Find<Button>(window, "RefreshResultsButton"));
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal(2, viewModel.Search.Results.Count);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task F5_OnTheResults_SearchesAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => !viewModel.Search.IsSearching);
      apiClient.Invocations.Clear();

      PressKey(window, Key.F5, PhysicalKey.F5);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task F5_FocusInTheSearchBox_SearchesAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => !viewModel.Search.IsSearching);
      PressCtrlK(window);
      apiClient.Invocations.Clear();

      PressKey(window, Key.F5, PhysicalKey.F5);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task F5_DocumentTabActive_DoesNotSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 1);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => !viewModel.Search.IsSearching);
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      apiClient.Invocations.Clear();

      PressKey(window, Key.F5, PhysicalKey.F5);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task F5_OnTheProcessingScreen_DoesNotSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => !viewModel.Search.IsSearching);
      viewModel.ShowProcessingCommand.Execute(null);
      Dispatcher.UIThread.RunJobs();
      apiClient.Invocations.Clear();

      PressKey(window, Key.F5, PhysicalKey.F5);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultRow_Clicked_PreviewsItAndPagesFlipAndOpenOpensATabThere()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, Guid childId) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Invoice.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Assert.False(Find<Border>(window, "PreviewPanel").IsVisible);

      Click(window, ResultRow(window, 0));
      await WaitForAsync(() => viewModel.Search.Preview.Pdf is not null && viewModel.Search.Preview.PageLabel.Length > 0);

      Assert.True(Find<Border>(window, "PreviewPanel").IsVisible);
      Assert.Equal("Document 10423 · Invoice.pdf", Find<TextBlock>(window, "PreviewTitleText").Text);
      Assert.Equal("No. 10423 · PDF · Sheet 1 of 2", Find<DetailPartsPanel>(window, "PreviewFactsText").Text);
      Assert.Equal("Sheet 1 of 2", Find<TextBlock>(window, "PreviewPageText").Text);
      Assert.Equal(PdfOf(bundleId), Find<PdfPageView>(window, "PreviewPageView").Pdf);

      Click(window, Find<Button>(window, "PreviewNextButton"));
      await WaitForAsync(() => !viewModel.Search.Preview.IsLoading);
      Assert.Equal("Sheet 2 of 2", Find<TextBlock>(window, "PreviewPageText").Text);
      Assert.Equal(PdfOf(childId), Find<PdfPageView>(window, "PreviewPageView").Pdf);

      Click(window, Find<Button>(window, "PreviewOpenButton"));
      await WaitForAsync(() => IsDocumentShown(viewModel));

      Assert.Equal("Sheet 2 of 2", Active(viewModel).PageLabel);
      Assert.Equal(PdfOf(childId), Find<PdfPageView>(window, "PageView").Pdf);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PreviewPane_EscapeOrCloseButton_ClosesIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Invoice.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Click(window, ResultRow(window, 0));
      Assert.True(viewModel.Search.Preview.IsOpen);

      window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      Dispatcher.UIThread.RunJobs();
      Assert.False(Find<Border>(window, "PreviewPanel").IsVisible);
      Assert.Null(viewModel.Search.SelectedResult);

      // Not a second click on the row: two clicks at one spot count as a double-click (the headless
      // clock doesn't move), which opens the viewer.
      viewModel.Search.SelectedResult = viewModel.Search.Results[0];
      Dispatcher.UIThread.RunJobs();
      Assert.True(Find<Border>(window, "PreviewPanel").IsVisible);
      Click(window, Find<Button>(window, "PreviewCloseButton"));
      Assert.False(Find<Border>(window, "PreviewPanel").IsVisible);
      Assert.Empty(viewModel.Documents.Documents);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchHelpButton_Clicked_OpensTheSyntaxHelp()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Button help = Find<Button>(window, "SearchHelpButton");

      Click(window, help);

      Flyout flyout = Assert.IsType<Flyout>(help.Flyout);
      Assert.True(flyout.IsOpen);
      StackPanel content = Assert.IsType<StackPanel>(flyout.Content);
      Assert.Contains("Exact phrase, on one sheet", TextsIn(content));
      Assert.Contains(SearchSyntaxHelp.Note, TextsIn(content));
      Assert.Equal(SearchSyntaxHelp.ToolTip, ToolTip.GetTip(Find<TextBox>(window, "SearchBox")));
      flyout.Hide();
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchBox_F1Pressed_OpensTheSyntaxHelp()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<TextBox>(window, "SearchBox"));

      window.KeyPress(Key.F1, RawInputModifiers.None, PhysicalKey.F1, null);
      window.KeyRelease(Key.F1, RawInputModifiers.None, PhysicalKey.F1, null);
      Dispatcher.UIThread.RunJobs();

      Flyout flyout = Assert.IsType<Flyout>(Find<Button>(window, "SearchHelpButton").Flyout);
      Assert.True(flyout.IsOpen);
      flyout.Hide();
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultsList_LongList_FetchesThumbnailsOnlyForRowsOnScreenAndMoreWhenScrolled()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 200, count: 50);
    List<Guid> fetched = [];
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) =>
      {
        fetched.Add(id);
        return TestImages.Png(Colors.LightSteelBlue, 30, 42);
      });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 50 && fetched.Count > 0);
      await viewModel.Search.Thumbnails.WhenIdleAsync();
      Dispatcher.UIThread.RunJobs();
      int onScreen = fetched.Count;
      Assert.InRange(onScreen, 1, 20);
      Assert.Null(viewModel.Search.Results[40].Image);

      ScrollViewer scroll = Find<ListBox>(window, "ResultsList").GetVisualDescendants().OfType<ScrollViewer>().First();
      scroll.Offset = new Vector(0, scroll.Extent.Height / 2);
      Dispatcher.UIThread.RunJobs();
      await viewModel.Search.Thumbnails.WhenIdleAsync();
      Dispatcher.UIThread.RunJobs();

      Assert.True(fetched.Count > onScreen);
      Assert.Null(viewModel.Search.Results[0].Image);
      Assert.True(fetched.Count < viewModel.Search.Results.Count);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_SearchScreenWithPreview_SavesLightAndDarkPngs()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient,
      FactsHit(10423, 1, "Lease_14_Harbor_St.pdf", [new SnippetPart("…the tenant shall keep the premises at ", false), new SnippetPart("14 Harbor Street", true), new SnippetPart(" in good repair.", false)])
        with
      { BundleId = bundleId, SheetId = bundleId, FileTitle = "Lease agreement, 14 Harbor Street", FileAuthor = "Alex Morgan" },
      FactsHit(10431, 2, "Invoice_INV-2207.pdf", [new SnippetPart("Rent for December, unit 3B, ", false), new SnippetPart("14 Harbor Street", true)]) with { FileAuthor = "Jordan Lee" },
      FactsHit(10440, 1, "Scan-0042.tif", [new SnippetPart("water damage reported at ", false), new SnippetPart("Harbor Street", true)]) with { ContentType = "image/tiff" },
      FactsHit(10388, 3, "Insurance_2027.docx", null) with { ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document" });
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(TestImages.Png(Colors.LightSteelBlue, 30, 42));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      viewModel.Search.Query = "\"harbor street\"";
      viewModel.Search.Filters.FileTypes[0].IsSelected = true;
      viewModel.Search.Filters.SelectUploadedPreset(UploadedPreset.Last30Days);
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 4);
      Click(window, ResultRow(window, 0));
      await WaitForAsync(() => !viewModel.Search.Preview.IsLoading);
      await viewModel.Search.Thumbnails.WhenIdleAsync();
      Dispatcher.UIThread.RunJobs();
      string light = ViewCapture.SavePng(window, "search-screen-light");

      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "search-screen-dark");

      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
      Click(window, Find<Button>(window, "SearchHelpButton"));
      string help = ViewCapture.SavePng(window, "search-syntax-help");
      ((Flyout?)Find<Button>(window, "SearchHelpButton").Flyout)?.Hide();

      Assert.All([light, dark, help], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }
}