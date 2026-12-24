using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-30: the sort as a field and a direction, and the list, table and grid views over one result set.
public class SearchViewModelResultViewTests
{
  private static readonly FakeTimeProvider Time = new();

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly Mock<ILocalPreferencesStore> _preferences = TestPreferences.Mock();
  private readonly LocalPreferencesService _service;

  public SearchViewModelResultViewTests()
  {
    _service = new LocalPreferencesService(_preferences.Object);
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(3, 0, SearchViewModel.PageSize, Enumerable.Range(1, 3).Select(i => new SearchHit(Guid.NewGuid(), Guid.NewGuid(), 1, i)).ToList()));
    _api.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
  }

  [Theory]
  [InlineData(SearchSortField.Title, false, SearchSort.TitleAscending)]
  [InlineData(SearchSortField.Pages, true, SearchSort.PagesDescending)]
  [InlineData(SearchSortField.Uploaded, true, SearchSort.UploadedNewest)]
  public async Task SelectedSortField_Chosen_SetsItsDefaultDirectionAndSearchesOnce(SearchSortField field, bool descending, SearchSort expected)
  {
    SearchViewModel viewModel = await SearchedAsync();

    viewModel.SelectedSortField = field;
    await WaitAsync(viewModel);

    Assert.Equal(descending, viewModel.IsSortDescending);
    VerifySearches(expected, Times.Once());
    VerifySearches(Times.Exactly(2));
  }

  [Fact]
  public async Task SelectedSortField_FromADescendingField_StartsTheNewFieldInItsOwnDirection()
  {
    SearchViewModel viewModel = await SearchedAsync();
    viewModel.SelectedSortField = SearchSortField.Pages;
    await WaitAsync(viewModel);

    viewModel.SelectedSortField = SearchSortField.Author;
    await WaitAsync(viewModel);

    Assert.False(viewModel.IsSortDescending);
    VerifySearches(SearchSort.AuthorAscending, Times.Once());
    VerifySearches(Times.Exactly(3));
  }

  [Fact]
  public async Task ReverseSortCommand_OnTitle_SearchesOnceWithTheOppositeOrder()
  {
    SearchViewModel viewModel = await SearchedAsync();
    viewModel.SelectedSortField = SearchSortField.Title;
    await WaitAsync(viewModel);

    viewModel.ReverseSortCommand.Execute(null);
    await WaitAsync(viewModel);

    Assert.True(viewModel.IsSortDescending);
    Assert.Equal("Sorted by Title, Z to A", viewModel.SortDescription);
    Assert.Equal("Reverse order (now Z to A)", viewModel.ReverseSortLabel);
    VerifySearches(SearchSort.TitleDescending, Times.Once());
    VerifySearches(Times.Exactly(3));
  }

  [Fact]
  public void ReverseSortCommand_Relevance_IsDisabled()
  {
    SearchViewModel viewModel = Create();

    Assert.False(viewModel.CanReverseSort);
    Assert.False(viewModel.ReverseSortCommand.CanExecute(null));
    Assert.Equal("Sorted by relevance", viewModel.SortDescription);

    viewModel.SelectedSortField = SearchSortField.Author;

    Assert.True(viewModel.ReverseSortCommand.CanExecute(null));
  }

  [Fact]
  public async Task SortByColumnCommand_OnTheActiveColumn_ReversesIt()
  {
    SearchViewModel viewModel = await SearchedAsync();
    viewModel.SortByColumnCommand.Execute(SearchSortField.Title);
    await WaitAsync(viewModel);

    viewModel.SortByColumnCommand.Execute(SearchSortField.Title);
    await WaitAsync(viewModel);

    Assert.Equal((SearchSortField.Title, true), (viewModel.SelectedSortField, viewModel.IsSortDescending));
    VerifySearches(SearchSort.TitleAscending, Times.Once());
    VerifySearches(SearchSort.TitleDescending, Times.Once());
    VerifySearches(Times.Exactly(3));
  }

  [Fact]
  public async Task SortByColumnCommand_OnAnotherColumn_PicksItsDefaultDirection()
  {
    SearchViewModel viewModel = await SearchedAsync();
    viewModel.SortByColumnCommand.Execute(SearchSortField.Title);
    viewModel.ReverseSortCommand.Execute(null);
    await WaitAsync(viewModel);

    viewModel.SortByColumnCommand.Execute(SearchSortField.Pages);
    await WaitAsync(viewModel);

    Assert.Equal((SearchSortField.Pages, true), (viewModel.SelectedSortField, viewModel.IsSortDescending));
    VerifySearches(SearchSort.PagesDescending, Times.Once());
  }

  [Fact]
  public void SortByColumnCommand_Headers_FollowTheOrder()
  {
    SearchViewModel viewModel = Create();

    Assert.All(new[] { viewModel.TypeHeader, viewModel.NumberHeader, viewModel.TitleHeader, viewModel.PagesHeader, viewModel.AuthorHeader, viewModel.UploadedHeader }, h => Assert.False(h.IsActive));
    Assert.Equal("Sort by title", viewModel.TitleHeader.AccessibleName);

    viewModel.SortByColumnCommand.Execute(SearchSortField.Title);

    Assert.True(viewModel.TitleHeader.ShowsAscending);
    Assert.False(viewModel.TitleHeader.ShowsDescending);
    Assert.Equal("Sort by title, sorted A to Z", viewModel.TitleHeader.AccessibleName);
    Assert.False(viewModel.PagesHeader.IsActive);

    viewModel.SortByColumnCommand.Execute(SearchSortField.Title);

    Assert.True(viewModel.TitleHeader.ShowsDescending);
    Assert.Equal("Sort by title, sorted Z to A", viewModel.TitleHeader.AccessibleName);
  }

  [Fact]
  public void Constructor_SavedView_IsTheStartViewAndIsNotSavedAgain()
  {
    Mock<ILocalPreferencesStore> store = TestPreferences.Mock(new LocalPreferences(ResultView.Grid));

    SearchViewModel viewModel = new(_api.Object, Time, new MetadataLists(_api.Object, Time), new LocalPreferencesService(store.Object));

    Assert.Equal(ResultView.Grid, viewModel.ResultView);
    Assert.True(viewModel.IsGridView);
    store.Verify(s => s.Load(), Times.Once);
    store.Verify(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void Constructor_NullPreferences_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SearchViewModel(_api.Object, Time, new MetadataLists(_api.Object, Time), null!)); // null! tests the guard.
  }

  [Theory]
  [InlineData(ResultView.Table)]
  [InlineData(ResultView.Grid)]
  public async Task ShowViewCommand_AfterASearch_KeepsResultsTicksAndSelectionRunsNoSearchAndSavesTheView(ResultView view)
  {
    SearchViewModel viewModel = await SearchedAsync();
    viewModel.ToggleSelection(viewModel.Results[1], extendRange: false);
    viewModel.SelectedResult = viewModel.Results[2];
    List<SearchResultItem> before = [.. viewModel.Results];

    (view == ResultView.Table ? viewModel.ShowTableCommand : viewModel.ShowGridCommand).Execute(null);
    await _service.PendingSave;

    Assert.Equal(view, viewModel.ResultView);
    Assert.Equal(before, viewModel.Results);
    Assert.True(viewModel.Results[1].IsSelected);
    Assert.Same(before[2], viewModel.SelectedResult);
    VerifySearches(Times.Once());
    _preferences.Verify(s => s.SaveAsync(new LocalPreferences(view), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ShowListCommand_FromTheGrid_SavesTheList()
  {
    SearchViewModel viewModel = Create();
    viewModel.ShowGridCommand.Execute(null);

    viewModel.ShowListCommand.Execute(null);
    await _service.PendingSave;

    Assert.True(viewModel.IsListView);
    _preferences.Verify(s => s.SaveAsync(new LocalPreferences(ResultView.List), It.IsAny<CancellationToken>()), Times.Once);
  }

  // PREF-1: the default sort and the view kept by the preferences service.
  [Fact]
  public void Constructor_DefaultSort_IsTheStartSortWithoutASearch()
  {
    LocalPreferencesService service = TestPreferences.Service(new LocalPreferences(DefaultSortField: SearchSortField.Title, DefaultSortDescending: true));

    SearchViewModel viewModel = new(_api.Object, Time, new MetadataLists(_api.Object, Time), service);

    Assert.Equal((SearchSortField.Title, true), (viewModel.SelectedSortField, viewModel.IsSortDescending));
    Assert.Equal(SearchSort.TitleDescending, viewModel.CurrentSort);
    Assert.True(viewModel.TitleHeader.ShowsDescending);
    VerifySearches(Times.Never());
  }

  [Fact]
  public async Task DefaultSortChanged_ResultsShown_SearchesOnceWithItAndShowsIt()
  {
    SearchViewModel viewModel = await SearchedAsync();

    _service.Update(p => p with { DefaultSortField = SearchSortField.Title, DefaultSortDescending = false });
    await WaitAsync(viewModel);

    Assert.Equal(SearchSortField.Title, viewModel.SelectedSortField);
    Assert.Equal("Sorted by Title, A to Z", viewModel.SortDescription);
    VerifySearches(SearchSort.TitleAscending, Times.Once());
    VerifySearches(Times.Exactly(2));
  }

  [Fact]
  public async Task SessionSortChanges_BoxReverseAndHeaders_NeverChangeTheDefault()
  {
    SearchViewModel viewModel = await SearchedAsync();

    viewModel.SelectedSortField = SearchSortField.Title;
    await WaitAsync(viewModel);
    viewModel.ReverseSortCommand.Execute(null);
    await WaitAsync(viewModel);
    viewModel.SortByColumnCommand.Execute(SearchSortField.Pages);
    await WaitAsync(viewModel);
    await _service.PendingSave;

    Assert.Equal(LocalPreferences.Default, _service.Current);
    _preferences.Verify(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task Clear_AfterASessionSort_RestoresTheDefaultSortWithoutASearch()
  {
    LocalPreferencesService service = TestPreferences.Service(new LocalPreferences(DefaultSortField: SearchSortField.Pages, DefaultSortDescending: true));
    SearchViewModel viewModel = new(_api.Object, Time, new MetadataLists(_api.Object, Time), service);
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.SelectedSortField = SearchSortField.Title;
    await WaitAsync(viewModel);

    viewModel.Clear();

    Assert.Equal((SearchSortField.Pages, true), (viewModel.SelectedSortField, viewModel.IsSortDescending));
    VerifySearches(Times.Exactly(2));
  }

  [Fact]
  public async Task ViewChangedByTheService_SwitchesTheViewWithoutASearch()
  {
    SearchViewModel viewModel = await SearchedAsync();

    _service.Update(p => p with { View = ResultView.Grid });

    Assert.Equal(ResultView.Grid, viewModel.ResultView);
    Assert.True(viewModel.IsGridView);
    VerifySearches(Times.Once());
  }

  [Fact]
  public async Task ShowThumbnail_TableView_RequestsNoThumbnail()
  {
    SearchViewModel viewModel = await SearchedAsync();
    viewModel.ShowTableCommand.Execute(null);

    viewModel.ShowThumbnail(viewModel.Results[0]);
    await viewModel.Thumbnails.WhenIdleAsync();

    Assert.Null(viewModel.Results[0].Image);
    _api.Verify(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ShowThumbnail_GridView_RequestsTheThumbnail()
  {
    SearchViewModel viewModel = await SearchedAsync();
    viewModel.ShowGridCommand.Execute(null);

    viewModel.ShowThumbnail(viewModel.Results[0]);
    await viewModel.Thumbnails.WhenIdleAsync();

    Assert.Equal([1], viewModel.Results[0].Image);
  }

  private SearchViewModel Create() => new(_api.Object, Time, new MetadataLists(_api.Object, Time), _service);

  private async Task<SearchViewModel> SearchedAsync()
  {
    SearchViewModel viewModel = Create();
    await viewModel.SearchCommand.ExecuteAsync(null);
    return viewModel;
  }

  private static async Task WaitAsync(SearchViewModel viewModel)
  {
    if (viewModel.SearchCommand.ExecutionTask is Task task)
    {
      await task;
    }
  }

  private void VerifySearches(SearchSort sort, Times times) =>
    _api.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), sort, 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), times);

  private void VerifySearches(Times times) =>
    _api.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), times);
}