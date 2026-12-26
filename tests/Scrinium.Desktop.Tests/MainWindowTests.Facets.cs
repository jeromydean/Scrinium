using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LiveChartsCore.Kernel;
using LiveChartsCore.SkiaSharpView.Avalonia;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// POC-6 slice 5: the filter panel's counts, Uploaded by and the uploads histogram, driven with real clicks.
public sealed partial class MainWindowTests
{
  private const string MePrincipal = "0198a3b4-0000-7000-8000-0000000000e1";

  private static SearchFacets PanelFacets(long contract = 402, long invoice = 51, IReadOnlyList<FacetTag>? tags = null) => new(
    [new FacetDocumentType(ContractType.Id, contract), new FacetDocumentType(InvoiceType.Id, invoice), new FacetDocumentType(null, 3)],
    [new FacetFileType("application/pdf", 410), new FacetFileType("image/tiff", 46)],
    tags ?? [new FacetTag(FinanceTag.Id, 12), new FacetTag(LegalTag.Id, 4)],
    [new FacetUploader(MePrincipal, "Robin Diaz", true, 9), new FacetUploader("0198a3b4-0000-7000-8000-0000000000e2", "Jordan Lee", false, 30)],
    7,
    new FacetHistogram("day", "UTC", Enumerable.Range(1, 30).Select(d => new FacetHistogramBucket(new DateOnly(2026, 11, 22).AddDays(d), 5)).ToList()),
    11,
    [new FacetFileTypeGroup("pdf", 410), new FacetFileTypeGroup("images", 46)],
    [new FacetAuthor("Alex Morgan", 21), new FacetAuthor("Jo Lee", 4)]);

  private static void AnswerFacets(Mock<IScriniumApiClient> apiClient, SearchFacets facets) =>
    apiClient.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(facets);

  private static async Task<(MainWindow Window, MainWindowViewModel ViewModel, FakeTimeProvider Clock)> ShowWithFacetsAsync(Mock<IScriniumApiClient> apiClient)
  {
    FakeTimeProvider clock = LocalClock();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), searchClock: clock, openFilters: true);
    await SignInWithListsAsync(viewModel);
    await WaitForAsync(() => viewModel.Search.HasAnswered);
    await viewModel.Search.PendingFacets;
    Dispatcher.UIThread.RunJobs();
    return (window, viewModel, clock);
  }

  // The count shown beside an option of one of the panel's lists (its CheckBox's content is the label).
  private static string? CountBeside(Window window, string list, string label)
  {
    Dispatcher.UIThread.RunJobs();
    Grid row = Find<ItemsControl>(window, list).GetVisualDescendants().OfType<Grid>()
      .First(g => g.Children.OfType<CheckBox>().Any(c => Equals(c.Content, label)));
    return row.Children.OfType<TextBlock>().Single(t => t.Classes.Contains("facetCount")).Text;
  }

  private static CheckBox UploaderCheckBox(Window window, string label)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<ItemsControl>(window, "FilterUploaders").GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, label));
  }

  // LiveCharts measures its columns on its own throttled timer (real time); a click before that finds no column.
  private static async Task WaitForColumnsAsync(UploadHistogram histogram)
  {
    CartesianChart chart = histogram.GetVisualDescendants().OfType<CartesianChart>().Single();
    for (int i = 0; i < 250 && !HasColumns(chart); i++)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Delay(20, TestContext.Current.CancellationToken);
    }

    Dispatcher.UIThread.RunJobs();
    Assert.True(HasColumns(chart), "The histogram never drew its columns.");
  }

  private static bool HasColumns(CartesianChart chart)
  {
    List<ChartPoint> points = chart.Series.SelectMany(s => s.Fetch(chart.CoreChart)).ToList();
    return points.Count > 0 && points.All(p => p.Context.Visual is not null);
  }

  private static string N(long value) => value.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);

  [AvaloniaFact]
  public async Task FacetCounts_SearchAnswered_ShownBesideTheOptionsLightAndDark()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerFacets(apiClient, PanelFacets());
    (MainWindow window, MainWindowViewModel viewModel, _) = await ShowWithFacetsAsync(apiClient);
    try
    {
      Assert.Equal(N(402), CountBeside(window, "FilterDocumentTypes", "Contract"));
      Assert.Equal(N(3), CountBeside(window, "FilterDocumentTypes", "No type"));
      Assert.Equal(N(410), CountBeside(window, "FilterFileTypes", "PDF"));
      Assert.Equal(["PDF", "Word and text", "Excel", "PowerPoint", "Images"], FileTypeBoxes(window).Select(b => b.Content as string));
      Assert.Equal(N(46), CountBeside(window, "FilterFileTypes", "Images"));
      ViewCapture.SavePng(window, "facets-panel-short");
      ToggleButton expander = Find<ItemsControl>(window, "FilterFileTypes").GetVisualDescendants().OfType<ToggleButton>()
        .Single(b => AutomationProperties.GetName(b) == "Show the types of Images");
      expander.BringIntoView();
      Click(window, expander);
      Assert.Equal(N(46), CountBeside(window, "FilterFileTypes", "TIFF"));
      Assert.Equal(N(0), CountBeside(window, "FilterFileTypes", "PNG"));
      Assert.Equal(N(21), CountBeside(window, "FilterAuthors", "Alex Morgan"));
      Assert.Equal(N(9), CountBeside(window, "FilterUploaders", "Me"));
      Assert.Contains(N(12), TagToggle(window, "Finance").GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
      Assert.Equal("Contract, 402 documents, document type filter", AutomationProperties.GetName(DocumentTypeCheckBox(window, "Contract")));
      Assert.Equal("Routed to me (7)", Find<ToggleSwitch>(window, "RoutedToMeToggle").OnContent);
      Assert.True(Find<UploadHistogram>(window, "UploadHistogram").IsVisible);
      Assert.False(Find<TextBlock>(window, "FacetsUnavailable").IsVisible);

      string light = ViewCapture.SavePng(window, "facets-panel-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "facets-panel-dark");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
      Assert.True(File.Exists(light) && File.Exists(dark));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("DocumentTypesShowAllButton", "FilterDocumentTypes", 5, 9, "document types")]
  public async Task TypesShowAll_ClickedTwice_ListsEveryTypeThenTheShortList(string button, string list, int few, int all, string named)
  {
    List<DocumentTypeSummary> types = Enumerable.Range(1, 8).Select(n => ContractType with { Id = new Guid(n, 0, 0, new byte[8]), Name = $"Type {n:00}" }).ToList();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    apiClient.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>(types, "d"));
    AnswerFacets(apiClient, PanelFacets() with { DocumentTypes = types.Select((t, i) => new FacetDocumentType(t.Id, i + 1)).ToList() });
    (MainWindow window, _, _) = await ShowWithFacetsAsync(apiClient);
    try
    {
      int Rows() => Find<ItemsControl>(window, list).GetVisualDescendants().OfType<CheckBox>().Count();
      Button link = Find<Button>(window, button);
      Assert.Equal(few, Rows());
      Assert.Equal("Show all " + named, AutomationProperties.GetName(link));
      link.BringIntoView();

      Click(window, link);
      Assert.Equal(all, Rows());
      Assert.Equal("Show less", link.Content);

      link.BringIntoView();
      Click(window, link);
      Assert.Equal(few, Rows());
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TypeTicked_CountsAnswered_TheOtherTypesKeepTheirCounts()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerFacets(apiClient, PanelFacets());
    (MainWindow window, MainWindowViewModel viewModel, FakeTimeProvider clock) = await ShowWithFacetsAsync(apiClient);
    try
    {
      AnswerFacets(apiClient, PanelFacets(tags: [new FacetTag(FinanceTag.Id, 2)]));

      Click(window, DocumentTypeCheckBox(window, "Contract"));
      clock.Advance(SearchViewModel.FilterDebounce);
      await viewModel.Search.PendingFilterApply;
      await WaitForAsync(() => !viewModel.Search.IsSearching);
      await viewModel.Search.PendingFacets;

      apiClient.Verify(
        c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.DocumentTypeIds.SequenceEqual(new[] { ContractType.Id })), new FacetLimits(10, 10, 10), It.IsAny<CancellationToken>()),
        Times.Once);
      Assert.True(DocumentTypeCheckBox(window, "Contract").IsChecked);
      Assert.Equal(N(51), CountBeside(window, "FilterDocumentTypes", "Invoice"));
      Assert.Contains(N(2), TagToggle(window, "Finance").GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task UploadedByMe_Clicked_SearchesForTheCallersUploadsAndShowsItsChip()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerFacets(apiClient, PanelFacets());
    (MainWindow window, MainWindowViewModel viewModel, FakeTimeProvider clock) = await ShowWithFacetsAsync(apiClient);
    try
    {
      CheckBox me = UploaderCheckBox(window, "Me");
      me.BringIntoView();
      Click(window, me);
      clock.Advance(SearchViewModel.FilterDebounce);
      await viewModel.Search.PendingFilterApply;
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(
        c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.UploadedBy.SequenceEqual(new[] { MePrincipal })), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
      Assert.Equal("Uploaded by: Me", QuickText(window, "QuickUploadedByFilter"));
      Assert.Equal(["Me", "Jordan Lee"], Find<ItemsControl>(window, "FilterUploaders").GetVisualDescendants().OfType<CheckBox>().Select(c => c.Content as string));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TagsShowAll_Clicked_AsksForUpTo200AndListsEveryCountedTag()
  {
    List<TagSummary> tags = Enumerable.Range(1, 12).Select(n => new TagSummary(new Guid(n, 0, 0, new byte[8]), $"Tag {n:00}", "teal", null, false)).ToList();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>(tags, "t"));
    apiClient.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([ContractType], "d"));
    AnswerFacets(apiClient, PanelFacets(tags: tags.Take(10).Select((t, i) => new FacetTag(t.Id, 20 - i)).ToList()));
    (MainWindow window, MainWindowViewModel viewModel, _) = await ShowWithFacetsAsync(apiClient);
    try
    {
      Assert.Equal(10, viewModel.Search.Filters.TagOptions.Count);
      Button showAll = Find<Button>(window, "TagsShowAllButton");
      Assert.True(showAll.IsVisible);
      AnswerFacets(apiClient, PanelFacets(tags: tags.Select((t, i) => new FacetTag(t.Id, 20 - i)).ToList()));

      Click(window, showAll);
      await viewModel.Search.PendingFacets;
      Dispatcher.UIThread.RunJobs();

      apiClient.Verify(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), new FacetLimits(200, 10, 10), It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal(12, viewModel.Search.Filters.TagOptions.Count);
      Assert.Equal("Show less", showAll.Content);
      TagToggle(window, "Tag 12");
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HistogramBar_Clicked_SetsTheUploadedRangeToItsDayAndSearches()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerFacets(apiClient, PanelFacets());
    (MainWindow window, MainWindowViewModel viewModel, _) = await ShowWithFacetsAsync(apiClient);
    try
    {
      UploadHistogram histogram = Find<UploadHistogram>(window, "UploadHistogram");
      histogram.BringIntoView();
      Dispatcher.UIThread.RunJobs();
      await WaitForColumnsAsync(histogram);

      // A real click low in the last column (every column is equally tall): 22 Dec 2026, the last of the 30 days.
      Point point = histogram.TranslatePoint(new Point(histogram.Bounds.Width * 29.5 / 30, histogram.Bounds.Height - 4), window)
        ?? throw new InvalidOperationException("The histogram is not in the window.");
      window.MouseDown(point, MouseButton.Left);
      window.MouseUp(point, MouseButton.Left);
      Dispatcher.UIThread.RunJobs();
      await WaitForAsync(() => viewModel.Search.QuickFilters.Date.HasSelection);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      Assert.Equal("Uploaded: 22 Dec 2026 – 22 Dec 2026", QuickText(window, "QuickDateFilter"));
      Assert.True(Find<CalendarDatePicker>(window, "FilterUploadedFrom").IsVisible);
      apiClient.Verify(
        c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.UploadedFrom == new DateOnly(2026, 12, 22) && f.UploadedTo == new DateOnly(2026, 12, 22)), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
      Assert.StartsWith("Uploads per day, 23 Nov to 22 Dec 2026", AutomationProperties.GetName(histogram), StringComparison.Ordinal);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FacetsFail_SearchAnswered_SaysCountsUnavailableAndFiltersStillWork()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    apiClient.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The search index did not answer."));
    (MainWindow window, MainWindowViewModel viewModel, FakeTimeProvider clock) = await ShowWithFacetsAsync(apiClient);
    try
    {
      TextBlock unavailable = Find<TextBlock>(window, "FacetsUnavailable");
      Assert.True(unavailable.IsVisible);
      Assert.Equal("Counts unavailable", unavailable.Text);
      Assert.Equal("The search index did not answer.", ToolTip.GetTip(unavailable));
      Assert.Equal(string.Empty, CountBeside(window, "FilterDocumentTypes", "Contract"));
      Assert.False(Find<UploadHistogram>(window, "UploadHistogram").IsVisible);
      string shot = ViewCapture.SavePng(window, "facets-unavailable");

      Click(window, DocumentTypeCheckBox(window, "Invoice"));
      clock.Advance(SearchViewModel.FilterDebounce);
      await viewModel.Search.PendingFilterApply;
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(
        c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.DocumentTypeIds.SequenceEqual(new[] { InvoiceType.Id })), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
      Assert.True(File.Exists(shot));
    }
    finally
    {
      window.Close();
    }
  }
}