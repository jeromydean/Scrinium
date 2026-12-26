using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-6 slice 5: the counts are asked for after each search's first page, separately from the results.
public sealed class SearchViewModelFacetsTests
{
  private static readonly TagSummary Finance = new(Guid.NewGuid(), "Finance", "teal", null, false);
  private static readonly DocumentTypeSummary Contract = new(Guid.NewGuid(), "Contract", null, false);

  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));
  private readonly Mock<IScriniumApiClient> _api = new();

  public SearchViewModelFacetsTests()
  {
    _api.Setup(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([Finance], "t"));
    _api.Setup(a => a.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([Contract], "d"));
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, SearchFilters _, SearchSort _, int offset, int _, CancellationToken _) =>
        new SearchPage(120, offset, SearchViewModel.PageSize, Enumerable.Range(offset, 50).Select(i => new SearchHit(Guid.NewGuid(), Guid.NewGuid(), 1, (long)i)).ToList()));
  }

  private static SearchFacets Facets(long contract = 402, long untyped = 3, IReadOnlyList<FacetHistogramBucket>? buckets = null) =>
    new(
      [new FacetDocumentType(Contract.Id, contract), new FacetDocumentType(null, untyped)],
      [new FacetFileType("application/pdf", 400)],
      [new FacetTag(Finance.Id, 12)],
      [new FacetUploader("p-me", "Robin Diaz", true, 5)],
      7,
      new FacetHistogram("day", "UTC", buckets ?? [new FacetHistogramBucket(new DateOnly(2026, 12, 18), 34)]),
      9);

  private void AnswerFacets(SearchFacets facets) =>
    _api.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>())).ReturnsAsync(facets);

  private async Task<SearchViewModel> SearchedAsync(string query = "invoice")
  {
    MetadataLists lists = new(_api.Object, _time);
    await lists.LoadAsync(TestContext.Current.CancellationToken);
    SearchViewModel viewModel = new(_api.Object, _time, lists, TestPreferences.Service()) { Query = query };
    await viewModel.SearchCommand.ExecuteAsync(null);
    await viewModel.PendingFacets;
    return viewModel;
  }

  [Fact]
  public async Task SearchCommand_Answered_AsksForFacetsWithTheSameQueryAndFiltersAndShowsTheCounts()
  {
    AnswerFacets(Facets());

    SearchViewModel viewModel = await SearchedAsync();

    _api.Verify(c => c.GetSearchFacetsAsync("invoice", SearchFilters.None, new FacetLimits(10, 10, 10), It.IsAny<CancellationToken>()), Times.Once);
    Assert.True(viewModel.HasFacets);
    Assert.Equal(402, viewModel.Filters.DocumentTypeOptions.Single(o => o.Name == "Contract").Count);
    Assert.Equal(3, viewModel.Filters.DocumentTypeOptions[^1].Count);
    Assert.Equal("Routed to me (7)", viewModel.Filters.RoutedToMeLabel);
    Assert.Equal(["Me"], viewModel.Filters.UploaderOptions.Select(o => o.Label));
    Assert.Single(viewModel.Filters.UploadBars);
  }

  [Fact]
  public async Task SearchCommand_TypeTicked_AsksAgainWithTheNewFilters()
  {
    AnswerFacets(Facets());
    SearchViewModel viewModel = await SearchedAsync();

    viewModel.Filters.DocumentTypeOptions.Single(o => o.Name == "Contract").IsSelected = true;
    _time.Advance(SearchViewModel.FilterDebounce);
    await viewModel.PendingFilterApply;
    await viewModel.PendingFacets;

    _api.Verify(c => c.GetSearchFacetsAsync("invoice", It.Is<SearchFilters>(f => f.DocumentTypeIds.SequenceEqual(new[] { Contract.Id })), new FacetLimits(10, 10, 10), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task LoadMoreAndSortChange_SameQueryAndFilters_DontAskAgain()
  {
    AnswerFacets(Facets());
    SearchViewModel viewModel = await SearchedAsync();

    await viewModel.LoadMoreCommand.ExecuteAsync(null);
    viewModel.SelectedSortField = SearchSortField.Uploaded;
    if (viewModel.SearchCommand.ExecutionTask is Task sorting)
    {
      await sorting;
    }

    await viewModel.PendingFacets;
    _api.Verify(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.True(viewModel.HasFacets);
  }

  [Fact]
  public async Task SearchCommand_OlderFacetsAnswerArrivesLast_IsDropped()
  {
    TaskCompletionSource<SearchFacets> first = new();
    _api.SetupSequence(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()))
      .Returns(first.Task)
      .ReturnsAsync(Facets(contract: 2));
    MetadataLists lists = new(_api.Object, _time);
    await lists.LoadAsync(TestContext.Current.CancellationToken);
    SearchViewModel viewModel = new(_api.Object, _time, lists, TestPreferences.Service()) { Query = "old" };
    await viewModel.SearchCommand.ExecuteAsync(null);
    Task olderFacets = viewModel.PendingFacets;

    viewModel.Query = "new";
    await viewModel.SearchCommand.ExecuteAsync(null);
    await viewModel.PendingFacets;
    first.SetResult(Facets(contract: 999));
    await olderFacets;

    Assert.Equal(2, viewModel.Filters.DocumentTypeOptions.Single(o => o.Name == "Contract").Count);
  }

  [Fact]
  public async Task SearchCommand_FacetsFail_CountsHiddenWithTheErrorAndFiltersStillWork()
  {
    _api.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The index did not answer."));

    SearchViewModel viewModel = await SearchedAsync();

    Assert.False(viewModel.HasFacets);
    Assert.Equal("The index did not answer.", viewModel.FacetsError);
    Assert.True(viewModel.HasFacetsError);
    Assert.All(viewModel.Filters.DocumentTypeOptions, o => Assert.Null(o.Count));
    Assert.Equal(["Finance"], viewModel.Filters.TagOptions.Select(o => o.Name));
    Assert.Empty(viewModel.Filters.UploadBars);

    viewModel.Filters.TagOptions[0].IsSelected = true;
    _time.Advance(SearchViewModel.FilterDebounce);
    await viewModel.PendingFilterApply;
    _api.Verify(c => c.SearchAsync("invoice", It.Is<SearchFilters>(f => f.TagIds.SequenceEqual(new[] { Finance.Id })), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SearchCommand_AnswerAfterAFailure_ClearsTheError()
  {
    _api.SetupSequence(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("down"))
      .ReturnsAsync(Facets());
    SearchViewModel viewModel = await SearchedAsync();

    await viewModel.SearchCommand.ExecuteAsync(null);
    await viewModel.PendingFacets;

    Assert.Null(viewModel.FacetsError);
    Assert.True(viewModel.HasFacets);
  }

  [Fact]
  public async Task ShowAllTags_Switched_AsksAgainWithLimit200()
  {
    AnswerFacets(Facets());
    SearchViewModel viewModel = await SearchedAsync();

    viewModel.Filters.ToggleShowAllTagsCommand.Execute(null);
    await viewModel.PendingFacets;

    _api.Verify(c => c.GetSearchFacetsAsync("invoice", SearchFilters.None, new FacetLimits(200, 10, 10), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Show less", viewModel.Filters.TagsMoreText);
  }

  [Fact]
  public async Task ShowMoreAuthors_Switched_AsksAgainWithLimit200()
  {
    AnswerFacets(Facets());
    SearchViewModel viewModel = await SearchedAsync();

    viewModel.Filters.ToggleShowAllAuthorsCommand.Execute(null);
    await viewModel.PendingFacets;

    _api.Verify(c => c.GetSearchFacetsAsync("invoice", SearchFilters.None, new FacetLimits(10, 10, 200), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ShowMoreUploaders_Switched_AsksAgainWithLimit200()
  {
    AnswerFacets(Facets());
    SearchViewModel viewModel = await SearchedAsync();

    viewModel.Filters.ToggleShowAllUploadersCommand.Execute(null);
    await viewModel.PendingFacets;

    _api.Verify(c => c.GetSearchFacetsAsync("invoice", SearchFilters.None, new FacetLimits(10, 200, 10), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SelectUploadBarCommand_Bar_SetsTheRangeToItsPeriodAndSearches()
  {
    AnswerFacets(Facets());
    SearchViewModel viewModel = await SearchedAsync();
    viewModel.Filters.SelectUploadedPreset(UploadedPreset.Last30Days);

    await viewModel.SelectUploadBarCommand.ExecuteAsync(new UploadHistogramBar(new DateOnly(2026, 12, 14), 9, HistogramPeriod.Week));

    Assert.Equal(UploadedPreset.None, viewModel.Filters.UploadedPreset);
    Assert.Equal((new DateTime(2026, 12, 14), new DateTime(2026, 12, 20)), (viewModel.Filters.UploadedFrom, viewModel.Filters.UploadedTo));
    Assert.True(viewModel.Filters.IsUploadedRangeOpen);
    Assert.Equal("Uploaded: 14 Dec 2026 – 20 Dec 2026", viewModel.QuickFilters.Date.Text);
    _api.Verify(c => c.SearchAsync("invoice", It.Is<SearchFilters>(f => f.UploadedFrom == new DateOnly(2026, 12, 14) && f.UploadedTo == new DateOnly(2026, 12, 20)), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task UploadedByMe_Ticked_SearchesWithTheCallersPrincipalId()
  {
    AnswerFacets(Facets());
    SearchViewModel viewModel = await SearchedAsync();

    viewModel.Filters.UploaderOptions.Single(o => o.IsMe).IsSelected = true;
    _time.Advance(SearchViewModel.FilterDebounce);
    await viewModel.PendingFilterApply;

    _api.Verify(c => c.SearchAsync("invoice", It.Is<SearchFilters>(f => f.UploadedBy.Count == 1 && f.UploadedBy[0] == "p-me"), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Uploaded by: Me", viewModel.QuickFilters.UploadedBy.Text);
  }

  [Fact]
  public async Task Clear_AfterCounts_HidesThem()
  {
    AnswerFacets(Facets());
    SearchViewModel viewModel = await SearchedAsync();

    viewModel.Clear();

    Assert.False(viewModel.HasFacets);
    Assert.Empty(viewModel.Filters.UploadBars);
    Assert.All(viewModel.Filters.DocumentTypeOptions, o => Assert.Null(o.Count));
  }
}