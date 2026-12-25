using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// POC-5: document types and tags in the filter panel and on result rows, driven with real clicks.
public sealed partial class MainWindowTests
{
  private static readonly TagSummary FinanceTag = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "teal", null, false);
  private static readonly TagSummary LegalTag = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a2"), "Legal", "purple", null, false);
  private static readonly TagSummary ArchivedTag = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a3"), "2019 audit", "red", null, true);
  private static readonly DocumentTypeSummary ContractType = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b1"), "Contract", null, false);
  private static readonly DocumentTypeSummary InvoiceType = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b2"), "Invoice", null, false);

  [AvaloniaFact]
  public async Task TagFilterChip_Clicked_SearchesWithTheTagAndShowsItsChip()
  {
    FakeTimeProvider clock = LocalClock();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    AnswerLists(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), searchClock: clock, openFilters: true);
    try
    {
      await SignInWithListsAsync(viewModel);

      Click(window, TagToggle(window, "Legal"));
      clock.Advance(SearchViewModel.FilterDebounce);
      await viewModel.Search.PendingFilterApply;
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      Assert.True(TagToggle(window, "Legal").IsChecked);
      apiClient.Verify(
        c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.TagIds.SequenceEqual(new[] { LegalTag.Id })), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
      Assert.Contains("Tag: Legal", TextsIn(Find<ItemsControl>(window, "FilterChips")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task NoTypeCheckBox_Clicked_SearchesForDocumentsWithoutAType()
  {
    FakeTimeProvider clock = LocalClock();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    AnswerLists(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), searchClock: clock, openFilters: true);
    try
    {
      await SignInWithListsAsync(viewModel);

      Click(window, DocumentTypeCheckBox(window, "No type"));
      Click(window, DocumentTypeCheckBox(window, "Contract"));
      clock.Advance(SearchViewModel.FilterDebounce);
      await viewModel.Search.PendingFilterApply;
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(
        c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.IncludeUntyped && f.DocumentTypeIds.SequenceEqual(new[] { ContractType.Id })), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
      Assert.Contains("Type: Contract, No type", TextsIn(Find<ItemsControl>(window, "FilterChips")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ShowArchivedCheckBox_Clicked_ListsArchivedTagsMarked()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    AnswerLists(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), openFilters: true);
    try
    {
      await SignInWithListsAsync(viewModel);
      Assert.DoesNotContain("2019 audit (archived)", TextsIn(Find<ItemsControl>(window, "FilterTags")));

      Click(window, Find<CheckBox>(window, "FilterShowArchived"));

      Assert.Contains("2019 audit (archived)", TextsIn(Find<ItemsControl>(window, "FilterTags")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FilterPanel_NoTagsOrTypes_SaysWhoAddsThem()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), openFilters: true);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      Assert.True(IsShown(window, "FilterNoTags"));
      Assert.True(IsShown(window, "FilterNoDocumentTypes"));
      Assert.Equal(SearchFiltersViewModel.NoTagsText, Find<TextBlock>(window, "FilterNoTags").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultTagChip_Clicked_FiltersByTheTagWithoutOpeningTheDocument()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerSearchWith(apiClient, PropertiesHit(10423, "Office lease", ContractType, FinanceTag), PropertiesHit(10431, null, null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SignInWithListsAsync(viewModel);
      viewModel.Search.Query = "lease";
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 2);

      Button chip = ResultRow(window, 0).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ResultTagChip");
      Click(window, chip);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(
        c => c.SearchAsync("lease", It.Is<SearchFilters>(f => f.TagIds.SequenceEqual(new[] { FinanceTag.Id })), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
      Click(window, Find<Control>(window, "FiltersButton"));
      Assert.True(TagToggle(window, "Finance").IsChecked);
      Assert.False(IsDocumentShown(viewModel));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_FilterPanelAndRowsWithTypesAndTags_SavesLightAndDarkPngs()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerSearchWith(
      apiClient,
      PropertiesHit(10423, "Office lease, 14 Harbor Street", ContractType, FinanceTag, LegalTag),
      PropertiesHit(10431, "December rent", InvoiceType, FinanceTag),
      PropertiesHit(10440, null, null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), openFilters: true);
    try
    {
      await SignInWithListsAsync(viewModel);
      viewModel.Search.Query = "harbor";
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);
      Click(window, TagToggle(window, "Finance"));
      ViewCapture.SavePng(window, "search-properties-filters");
      Click(window, Find<Control>(window, "FiltersButton"));
      Click(window, ResultRow(window, 0));
      await WaitForAsync(() => !viewModel.Search.Preview.IsLoading);
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(["Finance", "Legal"], TextsIn(ResultRow(window, 0)).Where(t => t is "Finance" or "Legal"));
      Assert.Contains("Contract", Find<TextBlock>(window, "PreviewFactsText").Text);
      string light = ViewCapture.SavePng(window, "search-properties-light");

      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "search-properties-dark");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;

      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  private static void AnswerLists(Mock<IScriniumApiClient> apiClient)
  {
    apiClient.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new MetadataList<TagSummary>([FinanceTag, LegalTag, ArchivedTag], "t"));
    apiClient.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new MetadataList<DocumentTypeSummary>([ContractType, InvoiceType], "d"));
  }

  private static async Task SignInWithListsAsync(MainWindowViewModel viewModel)
  {
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitForAsync(() => viewModel.Search.Lists.Tags.Count > 0 || viewModel.Search.Lists.DocumentTypes.Count > 0);
    Dispatcher.UIThread.RunJobs();
  }

  private static SearchHit PropertiesHit(long documentNumber, string? title, DocumentTypeSummary? type, params TagSummary[] tags) =>
    FactsHit(documentNumber, 1, "Scan-" + documentNumber + ".pdf", null) with
    {
      Title = title,
      DocumentType = type is null ? null : new HitDocumentType(type.Id, type.Name),
      Tags = tags.Select(t => new HitTag(t.Id, t.Name, t.Color)).ToList(),
    };

  private static ToggleButton TagToggle(Window window, string name)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<ItemsControl>(window, "FilterTags").GetVisualDescendants().OfType<ToggleButton>()
      .Single(t => t.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == name || b.Text == name + " (archived)"));
  }

  private static CheckBox DocumentTypeCheckBox(Window window, string label)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<ItemsControl>(window, "FilterDocumentTypes").GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, label));
  }
}