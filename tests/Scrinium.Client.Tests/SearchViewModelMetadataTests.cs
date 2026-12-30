using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5 in the search: the lists feed the filter panel, a tag chip filters by its tag, and opening the panel refreshes the lists.
public sealed class SearchViewModelMetadataTests
{
  private static readonly TagSummary Finance = new(Guid.NewGuid(), "Finance", "teal", null, false);
  private static readonly DocumentTypeSummary Contract = new(Guid.NewGuid(), "Contract", null, false);

  [Fact]
  public async Task ListsLoaded_FilterPanelOffersTheirTypesAndTags()
  {
    Mock<IScriniumApiClient> api = Api();
    FakeTimeProvider time = new();
    MetadataLists lists = new(api.Object, time);
    SearchViewModel viewModel = new(api.Object, time, lists, TestPreferences.Service());

    await lists.LoadAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["Contract", "No type"], viewModel.Filters.DocumentTypeOptions.Select(o => o.Name));
    Assert.Equal(["Finance"], viewModel.Filters.TagOptions.Select(o => o.Name));
  }

  [Fact]
  public async Task FilterByCommand_TagChipOnARow_AddsTheTagFilterAndSearchesWithIt()
  {
    Mock<IScriniumApiClient> api = Api();
    SearchHit hit = new(Guid.NewGuid(), Guid.NewGuid(), 1, 7, Tags: [new HitTag(Finance.Id, "Finance", "teal")]);
    api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, SearchViewModel.PageSize, [hit]));
    FakeTimeProvider time = new();
    SearchViewModel viewModel = new(api.Object, time, new MetadataLists(api.Object, time), TestPreferences.Service()) { Query = "x" };
    await viewModel.SearchCommand.ExecuteAsync(null);
    TagChipItem chip = Assert.Single(viewModel.Results[0].Tags);

    await viewModel.FilterByCommand.ExecuteAsync(chip.Link);

    api.Verify(c => c.SearchAsync("x", It.Is<SearchFilters>(f => f.TagIds.SequenceEqual(new[] { Finance.Id })), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Tags: Finance", viewModel.QuickFilters.Tags.Text);
    Assert.Empty(viewModel.FilterChips);
    Assert.Null(viewModel.SelectedResult);
  }

  [Fact]
  public async Task FiltersOpened_RefreshesTheListsAtMostOnceAMinute()
  {
    Mock<IScriniumApiClient> api = Api();
    FakeTimeProvider time = new();
    SearchViewModel viewModel = new(api.Object, time, new MetadataLists(api.Object, time), TestPreferences.Service());

    viewModel.Filters.Panel.IsOpen = false;
    viewModel.Filters.Panel.IsOpen = true;
    await viewModel.PendingListRefresh;
    viewModel.Filters.Panel.IsOpen = false;
    viewModel.Filters.Panel.IsOpen = true;
    await viewModel.PendingListRefresh;
    api.Verify(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);

    time.Advance(MetadataLists.RefreshInterval);
    viewModel.Filters.Panel.IsOpen = false;
    viewModel.Filters.Panel.IsOpen = true;
    await viewModel.PendingListRefresh;
    api.Verify(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public void Constructor_NullLists_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SearchViewModel(new Mock<IScriniumApiClient>().Object, TimeProvider.System, null!, TestPreferences.Service())); // null! tests the guard.
  }

  private static Mock<IScriniumApiClient> Api()
  {
    Mock<IScriniumApiClient> api = new();
    api.Setup(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([Finance], "t"));
    api.Setup(a => a.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([Contract], "d"));
    return api;
  }
}