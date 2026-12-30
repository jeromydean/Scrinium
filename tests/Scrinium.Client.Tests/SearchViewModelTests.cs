using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public class SearchViewModelTests
{
  private static readonly Guid BundleId = Guid.Parse("22222222-2222-2222-2222-222222222222");

  // Only its local time zone is read: UTC unless a test sets another.
  private static readonly FakeTimeProvider Time = new();

  [Fact]
  public async Task SearchCommand_FirstPage_FillsResultsAndTotal()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("invoice", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 120, offset: 0, count: 50));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "  invoice " };

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal(50, viewModel.Results.Count);
    Assert.Equal(120, viewModel.Total);
    Assert.Equal("Document 0", viewModel.Results[0].Title);
    Assert.False(viewModel.IsSearching);
    Assert.Null(viewModel.SearchError);
    Assert.Equal("120 documents", viewModel.ResultSummary);
  }

  [Fact]
  public async Task SearchCommand_NoFiltersSet_SearchesWithSearchFiltersNone()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "invoice" };

    await viewModel.SearchCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync("invoice", SearchFilters.None, It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SearchCommand_WhilePending_IsSearchingAndNoSummary()
  {
    TaskCompletionSource<SearchPage> pending = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(pending.Task);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());

    Task running = viewModel.SearchCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsSearching);
    Assert.Null(viewModel.ResultSummary);
    pending.SetResult(Page(total: 0, offset: 0, count: 0));
    await running;
    Assert.False(viewModel.IsSearching);
  }

  [Fact]
  public async Task LoadMoreCommand_MoreResultsExist_AppendsTheNextPageWithTheRightOffset()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 50, count: 20));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "tax" };
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(70, viewModel.Results.Count);
    Assert.Equal("Document 50", viewModel.Results[50].Title);
    Assert.Equal("70 documents", viewModel.ResultSummary);
    Assert.False(viewModel.IsLoadingMore);
  }

  [Fact]
  public async Task LoadMoreCommand_QueryChangedAfterSearch_KeepsLoadingTheSearchedQuery()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 50, count: 20));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "tax" };
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.Query = "typed but not searched";

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(70, viewModel.Results.Count);
  }

  [Fact]
  public async Task LoadMoreCommand_EverythingLoaded_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 3, offset: 0, count: 3));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(3, viewModel.Results.Count);
  }

  [Fact]
  public async Task LoadMoreCommand_BeforeAnySearch_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task LoadMoreCommand_WhileSearching_DoesNothing()
  {
    TaskCompletionSource<SearchPage> second = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 100, offset: 0, count: 50))
      .Returns(second.Task);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    Task searching = viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    second.SetResult(Page(total: 100, offset: 0, count: 50));
    await searching;
  }

  [Fact]
  public async Task LoadMoreCommand_WhileLoadingMore_DoesNotStartASecondLoad()
  {
    TaskCompletionSource<SearchPage> more = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 200, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>())).Returns(more.Task);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    Task loading = viewModel.LoadMoreCommand.ExecuteAsync(null);
    Assert.True(viewModel.IsLoadingMore);

    viewModel.LoadMoreCommand.Execute(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>()), Times.Once);
    more.SetResult(Page(total: 200, offset: 50, count: 50));
    await loading;
    Assert.Equal(100, viewModel.Results.Count);
  }

  [Fact]
  public async Task LoadMoreCommand_AgainWhileLoadingMore_DoesNotCancelTheFirstLoad()
  {
    // Scrolling near the end of the list runs the command on every scroll step.
    TaskCompletionSource<SearchPage> more = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 200, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>()))
      .Returns((string _, SearchFilters _, SearchSort _, int _, int _, CancellationToken ct) => more.Task.WaitAsync(ct));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    Task loading = viewModel.LoadMoreCommand.ExecuteAsync(null);

    Task again = viewModel.LoadMoreCommand.ExecuteAsync(null);
    more.SetResult(Page(total: 200, offset: 50, count: 50));
    Exception? failure = await Record.ExceptionAsync(() => Task.WhenAll(loading, again).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

    Assert.Null(failure);
    Assert.Equal(100, viewModel.Results.Count);
    Assert.False(viewModel.IsLoadingMore);
    Assert.Null(viewModel.SearchError);
  }

  [Theory]
  [InlineData("search")]
  [InlineData("clear")]
  [InlineData("dispose")]
  public async Task LoadMoreCommand_ListReplacedWhileLoadingMore_CancelsTheLoadQuietly(string replacedBy)
  {
    List<CancellationToken> tokens = [];
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 200, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>()))
      .Callback((string _, SearchFilters _, SearchSort _, int _, int _, CancellationToken ct) => tokens.Add(ct))
      .Returns((string _, SearchFilters _, SearchSort _, int _, int _, CancellationToken ct) => new TaskCompletionSource<SearchPage>().Task.WaitAsync(TimeSpan.FromSeconds(30), ct));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    Task loading = viewModel.LoadMoreCommand.ExecuteAsync(null);

    switch (replacedBy)
    {
      case "search":
        await viewModel.SearchCommand.ExecuteAsync(null);
        break;
      case "clear":
        viewModel.Clear();
        break;
      default:
        viewModel.Dispose();
        break;
    }

    Exception? failure = await Record.ExceptionAsync(() => loading.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

    Assert.Null(failure);
    Assert.True(Assert.Single(tokens).IsCancellationRequested);
    Assert.Null(viewModel.SearchError);
  }

  [Fact]
  public async Task SearchCommand_FilterErrorWhileSearching_ShowsTheErrorAndStopsSearching()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .Returns((string _, SearchFilters _, SearchSort _, int _, int _, CancellationToken ct) => new TaskCompletionSource<SearchPage>().Task.WaitAsync(TimeSpan.FromSeconds(30), ct));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    Task searching = viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.Filters.UploadedFrom = new DateTime(2026, 12, 2);
    viewModel.Filters.UploadedTo = new DateTime(2026, 12, 1);

    await viewModel.SearchCommand.ExecuteAsync(null);
    Exception? failure = await Record.ExceptionAsync(() => searching.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

    Assert.Null(failure);
    Assert.Equal(SearchFiltersViewModel.UploadedRangeError, viewModel.SearchError);
    Assert.False(viewModel.IsSearching);
  }

  [Fact]
  public async Task LoadMoreCommand_MaxResultsLoaded_SendsNothingMoreAndTheMessageSaysSo()
  {
    // 200 pages of 50 are the 10,000 results the list loads; the first came with the search.
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, SearchFilters _, SearchSort _, int offset, int _, CancellationToken _) => Page(total: 20_000, offset: offset, count: 50));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    Assert.Equal("first 10,000 can be browsed", viewModel.ResultLimitHint);
    for (int i = 0; i < 198; i++)
    {
      await viewModel.LoadMoreCommand.ExecuteAsync(null);
    }

    Assert.Equal(9_950, viewModel.Results.Count);
    Assert.Null(viewModel.ResultLimitMessage);
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);
    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(10_000, viewModel.Results.Count);
    Assert.Contains(nameof(SearchViewModel.ResultLimitHint), changed);
    Assert.Contains(nameof(SearchViewModel.ResultLimitMessage), changed);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 9_950, 50, It.IsAny<CancellationToken>()), Times.Once);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsInRange(10_000, int.MaxValue, Moq.Range.Inclusive), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.Equal("20,000 documents", viewModel.ResultSummary);
    Assert.Equal("first 10,000 can be browsed", viewModel.ResultLimitHint);
    Assert.Equal("Showing the first 10,000 of 20,000 documents. Narrow your search or change the sort to see others.", viewModel.ResultLimitMessage);
  }

  [Fact]
  public async Task LoadMoreCommand_ShortPageBeforeTheLimit_AsksOnlyForWhatIsLeft()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, SearchFilters _, SearchSort _, int offset, int limit, CancellationToken _) => Page(total: 20_000, offset: offset, count: offset == 0 ? 9_970 : limit));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 9_970, 30, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(10_000, viewModel.Results.Count);
  }

  [Fact]
  public async Task SearchCommand_AfterTheLimitWasReached_RemovesHintAndMessage()
  {
    TaskCompletionSource<SearchPage> second = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 20_000, offset: 0, count: 10_000))
      .Returns(second.Task);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    Assert.NotNull(viewModel.ResultLimitMessage);

    Task searching = viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Null(viewModel.ResultLimitHint);
    Assert.Null(viewModel.ResultLimitMessage);
    second.SetResult(Page(total: 10_000, offset: 0, count: 50));
    await searching;
    Assert.Null(viewModel.ResultLimitHint);
    Assert.Null(viewModel.ResultLimitMessage);
  }

  [Fact]
  public async Task Clear_AfterTheLimitWasReached_RemovesHintAndMessage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 20_000, offset: 0, count: 10_000));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    Assert.NotNull(viewModel.ResultLimitHint);
    Assert.NotNull(viewModel.ResultLimitMessage);

    viewModel.Clear();

    Assert.Null(viewModel.ResultLimitHint);
    Assert.Null(viewModel.ResultLimitMessage);
  }

  [Fact]
  public async Task LoadMoreCommand_TotalCorrectedToTheLimit_RemovesHintAndShowsNoMessage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 10_001, offset: 0, count: 9_950));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 9_950, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 10_000, offset: 9_950, count: 50));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    Assert.NotNull(viewModel.ResultLimitHint);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(10_000, viewModel.Results.Count);
    Assert.Null(viewModel.ResultLimitHint);
    Assert.Null(viewModel.ResultLimitMessage);
  }

  [Fact]
  public async Task LoadMoreCommand_ApiError_SetsSearchErrorAndKeepsTheLoadedResults()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 100, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API cannot be reached."));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal("The API cannot be reached.", viewModel.SearchError);
    Assert.Equal(50, viewModel.Results.Count);
    Assert.False(viewModel.IsLoadingMore);
  }

  [Fact]
  public async Task LoadMoreCommand_EmptyPageBeforeTheTotal_StopsLoading()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 100, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 100, offset: 50, count: 0));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("50 documents", viewModel.ResultSummary);
  }

  [Fact]
  public async Task SearchCommand_SecondSearchWhileFirstPending_DropsTheFirstAnswer()
  {
    TaskCompletionSource<SearchPage> first = new();
    TaskCompletionSource<SearchPage> second = new();
    List<CancellationToken> tokens = [];
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("old", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .Callback((string _, SearchFilters _, SearchSort _, int _, int _, CancellationToken ct) => tokens.Add(ct))
      .Returns(first.Task);
    apiClient.Setup(c => c.SearchAsync("new", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).Returns(second.Task);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "old" };

    Task firstRun = viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.Query = "new";
    Task secondRun = viewModel.SearchCommand.ExecuteAsync(null);
    second.SetResult(new SearchPage(1, 0, 50, [new SearchHit(Guid.NewGuid(), BundleId, 1, 2)]));
    await secondRun;
    first.SetResult(new SearchPage(9, 0, 50, [new SearchHit(Guid.NewGuid(), BundleId, 1, 1)]));
    await firstRun;

    SearchResultItem item = Assert.Single(viewModel.Results);
    Assert.Equal("Document 2", item.Title);
    Assert.Equal(1, viewModel.Total);
    Assert.False(viewModel.IsSearching);
    Assert.True(Assert.Single(tokens).IsCancellationRequested);
  }

  [Fact]
  public async Task SearchCommand_ApiError_SetsSearchErrorAndLeavesResultsCleared()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 5, offset: 0, count: 5))
      .ThrowsAsync(new ScriniumApiException("Sign in again: the API didn't accept your sign-in."));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal("Sign in again: the API didn't accept your sign-in.", viewModel.SearchError);
    Assert.True(viewModel.HasSearchError);
    Assert.Empty(viewModel.Results);
    Assert.Equal(0, viewModel.Total);
    Assert.Null(viewModel.ResultSummary);
    Assert.False(viewModel.IsSearching);
  }

  [Fact]
  public async Task SearchCommand_AfterAnError_ClearsTheError()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached."))
      .ReturnsAsync(Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Null(viewModel.SearchError);
    Assert.False(viewModel.HasSearchError);
    Assert.Single(viewModel.Results);
  }

  [Fact]
  public async Task Clear_AfterASearch_EmptiesEverything()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 80, offset: 0, count: 50));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "tax" };
    await viewModel.SearchCommand.ExecuteAsync(null);

    viewModel.Clear();

    Assert.Equal(string.Empty, viewModel.Query);
    Assert.Empty(viewModel.Results);
    Assert.Equal(0, viewModel.Total);
    Assert.Null(viewModel.SearchError);
    Assert.Null(viewModel.ResultSummary);
    Assert.False(viewModel.IsSearching);
  }

  [Fact]
  public void Clear_TagsMatchedByAny_GoesBackToAll()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    viewModel.Filters.MatchAllTags = false;

    viewModel.Clear();

    Assert.True(viewModel.Filters.MatchAllTags);
  }

  [Fact]
  public async Task Clear_WhileSearchPending_DropsTheAnswer()
  {
    TaskCompletionSource<SearchPage> pending = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).Returns(pending.Task);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    Task running = viewModel.SearchCommand.ExecuteAsync(null);

    viewModel.Clear();
    pending.SetResult(Page(total: 3, offset: 0, count: 3));
    await running;

    Assert.Empty(viewModel.Results);
    Assert.False(viewModel.IsSearching);
    Assert.Null(viewModel.ResultSummary);
  }

  [Theory]
  [InlineData(0, 0, "No documents found.")]
  [InlineData(1, 1, "1 document")]
  [InlineData(2, 2, "2 documents")]
  [InlineData(50, 1234, "1,234 documents")]
  [InlineData(10_000, 20_000, "20,000 documents")]
  [InlineData(10_000, 10_000, "10,000 documents")]
  public void Summarize_Counts_ReturnsTheSentence(int shown, long total, string expected)
  {
    Assert.Equal(expected, SearchViewModel.Summarize(shown, total));
  }

  [Theory]
  [InlineData(0, null)]
  [InlineData(10_000, null)]
  [InlineData(10_001, "first 10,000 can be browsed")]
  public void DescribeResultLimit_Total_ReturnsTheHintOnlyOverTheLimit(long total, string? expected)
  {
    Assert.Equal(expected, SearchViewModel.DescribeResultLimit(total));
  }

  [Theory]
  [InlineData(0, 0, null)]
  [InlineData(9_950, 48_210, null)]
  [InlineData(10_000, 10_000, null)]
  [InlineData(10_000, 10_001, "Showing the first 10,000 of 10,001 documents. Narrow your search or change the sort to see others.")]
  [InlineData(10_000, 48_210, "Showing the first 10,000 of 48,210 documents. Narrow your search or change the sort to see others.")]
  public void DescribeResultLimitReached_Counts_ReturnsTheMessageOnlyAtTheLimit(int shown, long total, string? expected)
  {
    Assert.Equal(expected, SearchViewModel.DescribeResultLimitReached(shown, total));
  }

  [Theory]
  [InlineData(null, 0, "Search")]
  [InlineData("", 1284, "Search")]
  [InlineData("   ", 3, "Search")]
  [InlineData("harbor street", 1284, "\"harbor street\" · 1,284")]
  [InlineData("  invoice ", 0, "\"invoice\" · 0")]
  public void DescribeTab_QueryAndTotal_ReturnsTheTabTitle(string? query, long total, string expected)
  {
    Assert.Equal(expected, SearchViewModel.DescribeTab(query, total));
  }

  [Fact]
  public async Task TabTitle_SearchAnsweredThenCleared_FollowsTheAnswer()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("lease", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 1284, offset: 0, count: 50));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
    Assert.Equal("Search", viewModel.TabTitle);

    viewModel.Query = "lease";
    await viewModel.SearchCommand.ExecuteAsync(null);
    Assert.Equal("\"lease\" · 1,284", viewModel.TabTitle);
    Assert.Contains(nameof(SearchViewModel.TabTitle), changed);

    viewModel.Clear();
    Assert.Equal("Search", viewModel.TabTitle);
  }

  [Fact]
  public async Task SearchCommand_NoMatches_SummarySaysNoDocumentsFound()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 0, offset: 0, count: 0));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal("No documents found.", viewModel.ResultSummary);
  }

  [Fact]
  public async Task SearchCommand_HitWithoutNumberOnTheFirstPage_ShowsDocumentQuestionMarkAndPage1()
  {
    Guid sheetId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(2, 0, 50, [new SearchHit(sheetId, BundleId, 1, null), new SearchHit(Guid.NewGuid(), BundleId, 5, 10423)]));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Collection(
      viewModel.Results,
      r => Assert.Equal(("Document ?", "Page 1", sheetId, BundleId), (r.Title, r.Detail, r.SheetId, r.BundleId)),
      r => Assert.Equal(("Document 10423", "Page 5"), (r.Title, r.Detail)));
  }

  [Fact]
  public void Constructor_NullApiClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SearchViewModel(null!, Time, new MetadataLists(new Mock<IScriniumApiClient>().Object, Time), TestPreferences.Service())); // null! tests the guard.
  }

  [Fact]
  public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SearchViewModel(new Mock<IScriniumApiClient>().Object, null!, new MetadataLists(new Mock<IScriniumApiClient>().Object, Time), TestPreferences.Service())); // null! tests the guard.
  }

  [Fact]
  public async Task SearchCommand_FiltersSet_SendsTheBuiltFilters()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "invoice" };
    viewModel.Filters.FileName = "march";
    viewModel.Filters.FileTypes[0].IsSelected = true;

    await viewModel.SearchCommand.ExecuteAsync(null);

    apiClient.Verify(
      c => c.SearchAsync("invoice", It.Is<SearchFilters>(f => f.FileName == "march" && f.ContentTypes.Count == 1 && f.ContentTypes[0] == "application/pdf"), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()),
      Times.Once);
  }

  [Fact]
  public async Task SearchCommand_BlankQueryWithFilters_IsSent()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "   " };
    viewModel.Filters.FileName = "doe";

    await viewModel.SearchCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(string.Empty, It.Is<SearchFilters>(f => f.FileName == "doe"), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Single(viewModel.Results);
  }

  [Fact]
  public async Task SearchCommand_FilterError_SetsSearchErrorAndMakesNoCall()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    viewModel.Filters.UploadedFrom = new DateTime(2026, 12, 2);
    viewModel.Filters.UploadedTo = new DateTime(2026, 12, 1);

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal(SearchFiltersViewModel.UploadedRangeError, viewModel.SearchError);
    Assert.False(viewModel.IsSearching);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task LoadMoreCommand_FiltersChangedAfterSearch_SendsTheSearchedFilters()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 50, count: 20));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    viewModel.Filters.FileName = "march";
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.Filters.FileName = "april";

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(string.Empty, It.Is<SearchFilters>(f => f.FileName == "march"), It.IsAny<SearchSort>(), 50, 50, It.IsAny<CancellationToken>()), Times.Once);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.FileName == "april"), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ClearFiltersCommand_AfterASearch_EmptiesTheFiltersAndSearchesAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "tax" };
    viewModel.Filters.FileName = "doe";
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.ClearFiltersCommand.ExecuteAsync(null);

    Assert.Equal(0, viewModel.Filters.ActiveCount);
    apiClient.Verify(c => c.SearchAsync("tax", SearchFilters.None, It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ClearFiltersCommand_BeforeAnySearch_EmptiesTheFiltersWithoutSearching()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    viewModel.Filters.FileName = "doe";

    await viewModel.ClearFiltersCommand.ExecuteAsync(null);

    Assert.Equal(0, viewModel.Filters.ActiveCount);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SearchCommand_Results_UseTheLocalTimeZoneForTheUploadDay()
  {
    FakeTimeProvider time = new();
    time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2"));
    Mock<IScriniumApiClient> apiClient = new();
    SearchHit hit = new(Guid.NewGuid(), BundleId, 1, 5, UploadedAt: new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero));
    AnswerAnySearch(apiClient, new SearchPage(1, 0, 50, [hit]));
    SearchViewModel viewModel = new(apiClient.Object, time, new MetadataLists(apiClient.Object, time), TestPreferences.Service());

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal("Page 1 · Uploaded 2 Dec 2026", viewModel.Results[0].Detail);
  }

  [Fact]
  public async Task SearchCommand_Results_FetchNoThumbnailUntilARowIsShown()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 6, offset: 0, count: 6));
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => id.ToByteArray());
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    apiClient.Verify(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

    viewModel.ShowThumbnail(viewModel.Results[2]);
    await viewModel.Thumbnails.WhenIdleAsync();

    Assert.Equal(viewModel.Results[2].SheetId.ToByteArray(), viewModel.Results[2].Image);
    apiClient.Verify(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SearchCommand_NewSearchWhileThumbnailPending_DropsTheLateImage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("old", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 1, offset: 0, count: 1));
    apiClient.Setup(c => c.SearchAsync("new", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 1, offset: 0, count: 1));
    TaskCompletionSource<byte[]> oldThumbnail = new(TaskCreationOptions.RunContinuationsAsynchronously);
    apiClient.SetupSequence(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Returns(oldThumbnail.Task)
      .ReturnsAsync([2]);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "old" };
    await viewModel.SearchCommand.ExecuteAsync(null);
    SearchResultItem oldRow = viewModel.Results[0];
    viewModel.ShowThumbnail(oldRow);
    await Task.Yield();

    viewModel.Query = "new";
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.ShowThumbnail(viewModel.Results[0]);
    oldThumbnail.SetResult([1]);
    await viewModel.Thumbnails.WhenIdleAsync();

    Assert.Null(oldRow.Image);
    Assert.Equal([2], viewModel.Results[0].Image);
  }

  [Fact]
  public async Task SearchCommand_SortChosen_SendsThatSort()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    viewModel.SelectedSortField = SearchSortField.DocumentNumber;

    await viewModel.SearchCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(string.Empty, SearchFilters.None, SearchSort.DocumentNumberAscending, 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SelectedSortField_ChosenAfterASearch_SearchesOnceInItsDefaultDirection()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    viewModel.SelectedSortField = SearchSortField.Uploaded;
    await WaitForSearchAsync(viewModel);

    Assert.True(viewModel.IsSortDescending);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), SearchSort.Relevance, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), SearchSort.UploadedNewest, 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public void SelectedSortField_ChangedBeforeAnySearch_DoesNotSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());

    viewModel.SelectedSortField = SearchSortField.Uploaded;

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task FileTypeTicked_ThreeTimesAfterASearch_SearchesOnceAfterTheDebounce()
  {
    FakeTimeProvider time = new();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, time, new MetadataLists(apiClient.Object, time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    viewModel.Filters.FileTypes[0].IsSelected = true;
    viewModel.Filters.FileTypes[1].IsSelected = true;
    time.Advance(TimeSpan.FromMilliseconds(200));
    viewModel.Filters.FileTypes[2].IsSelected = true;
    time.Advance(TimeSpan.FromMilliseconds(299));
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    time.Advance(TimeSpan.FromMilliseconds(1));
    await viewModel.PendingFilterApply;

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.ContentTypes.Count == 3), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public void FileTypeTicked_BeforeAnySearch_DoesNotSearch()
  {
    FakeTimeProvider time = new();
    Mock<IScriniumApiClient> apiClient = new();
    SearchViewModel viewModel = new(apiClient.Object, time, new MetadataLists(apiClient.Object, time), TestPreferences.Service());

    viewModel.Filters.FileTypes[0].IsSelected = true;
    time.Advance(SearchViewModel.FilterDebounce);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task UploadedPreset_ChosenAfterASearch_SearchesFromThePresetsFirstDay()
  {
    FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, time, new MetadataLists(apiClient.Object, time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    viewModel.Filters.IsUploadedLast7Days = true;
    time.Advance(SearchViewModel.FilterDebounce);
    await viewModel.PendingFilterApply;

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.UploadedFrom == new DateOnly(2026, 12, 16) && f.UploadedTo == null), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ApplyTextFiltersCommand_TextChangedAfterASearch_SearchesAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.Filters.FileName = "doe";

    await viewModel.ApplyTextFiltersCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.FileName == "doe"), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ApplyTextFiltersCommand_TextUnchangedSinceTheSearch_DoesNotSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    viewModel.Filters.FileName = "doe";
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.ApplyTextFiltersCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public void FilterChips_FiltersSet_FollowThePanel()
  {
    SearchViewModel viewModel = new(new Mock<IScriniumApiClient>().Object, Time, new MetadataLists(new Mock<IScriniumApiClient>().Object, Time), TestPreferences.Service());

    viewModel.Filters.FileTypes[0].IsSelected = true;
    viewModel.Filters.FileName = "doe";

    Assert.True(viewModel.HasFilterChips);
    Assert.Equal(["File: PDF", "File name: doe"], viewModel.FilterChips.Select(c => c.Text));
  }

  [Fact]
  public async Task RemoveFilterChipCommand_AfterASearch_ClearsThatFilterAndSearchesOnce()
  {
    FakeTimeProvider time = new();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, time, new MetadataLists(apiClient.Object, time), TestPreferences.Service());
    viewModel.Filters.FileTypes[0].IsSelected = true;
    viewModel.Filters.FileName = "doe";
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.RemoveFilterChipCommand.ExecuteAsync(viewModel.FilterChips[0]);
    time.Advance(SearchViewModel.FilterDebounce);
    await viewModel.PendingFilterApply;

    Assert.Equal(["File name: doe"], viewModel.FilterChips.Select(c => c.Text));
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.ContentTypes.Count == 0 && f.FileName == "doe"), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task SelectedResult_Set_PreviewsIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 2, offset: 0, count: 2));
    apiClient.Setup(c => c.GetBundleSheetsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleSheets(BundleId, 1, []));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([9]);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    viewModel.SelectedResult = viewModel.Results[1];

    Assert.Same(viewModel.Results[1], viewModel.Preview.Item);
    Assert.True(viewModel.Preview.IsOpen);
  }

  // UI-19: a narrow search has no preview.
  [Fact]
  public async Task SelectedResult_PreviewSuppressed_KeepsThePreviewClosedUntilTheSuppressionEnds()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 2, offset: 0, count: 2));
    apiClient.Setup(c => c.GetBundleSheetsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleSheets(BundleId, 1, []));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.SelectedResult = viewModel.Results[0];
    Assert.True(viewModel.Preview.IsOpen);

    viewModel.IsPreviewSuppressed = true;
    Assert.False(viewModel.Preview.IsOpen);
    viewModel.SelectedResult = viewModel.Results[1];
    Assert.False(viewModel.Preview.IsOpen);

    viewModel.IsPreviewSuppressed = false;

    Assert.True(viewModel.Preview.IsOpen);
    Assert.Same(viewModel.Results[1], viewModel.Preview.Item);
  }

  [Fact]
  public async Task SearchCommand_WhilePreviewOpen_ClosesThePreview()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 2, offset: 0, count: 2));
    apiClient.Setup(c => c.GetBundleSheetsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleSheets(BundleId, 1, []));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.SelectedResult = viewModel.Results[0];

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Null(viewModel.SelectedResult);
    Assert.False(viewModel.Preview.IsOpen);
  }

  [Fact]
  public async Task ClosePreviewCommand_PreviewOpen_ClearsTheSelection()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    apiClient.Setup(c => c.GetBundleSheetsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleSheets(BundleId, 1, []));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.SelectedResult = viewModel.Results[0];

    viewModel.ClosePreviewCommand.Execute(null);

    Assert.Null(viewModel.SelectedResult);
    Assert.False(viewModel.Preview.IsOpen);
  }

  [Fact]
  public async Task Clear_AfterThumbnailsLoaded_EmptiesTheThumbnailCache()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.ShowThumbnail(viewModel.Results[0]);
    await viewModel.Thumbnails.WhenIdleAsync();

    viewModel.Clear();

    Assert.Equal(0, viewModel.Thumbnails.CachedCount);
  }

  [Fact]
  public void Constructor_BeforeAnySearch_HasNotAnsweredAndIsNotEmpty()
  {
    SearchViewModel viewModel = new(new Mock<IScriniumApiClient>().Object, Time, new MetadataLists(new Mock<IScriniumApiClient>().Object, Time), TestPreferences.Service());

    Assert.False(viewModel.HasAnswered);
    Assert.False(viewModel.IsEmptyResult);
  }

  [Fact]
  public async Task SearchCommand_NoHits_HasAnsweredAndIsEmpty()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 0, offset: 0, count: 0));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.True(viewModel.HasAnswered);
    Assert.True(viewModel.IsEmptyResult);
    Assert.Contains(nameof(SearchViewModel.HasAnswered), changed);
    Assert.Contains(nameof(SearchViewModel.IsEmptyResult), changed);
  }

  [Fact]
  public async Task SearchCommand_Hits_HasAnsweredAndIsNotEmpty()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 2, offset: 0, count: 2));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.True(viewModel.HasAnswered);
    Assert.False(viewModel.IsEmptyResult);
  }

  [Fact]
  public async Task SearchCommand_WhilePending_HasNotAnswered()
  {
    TaskCompletionSource<SearchPage> pending = new();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 0, offset: 0, count: 0));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Returns(pending.Task);

    Task running = viewModel.SearchCommand.ExecuteAsync(null);

    Assert.False(viewModel.HasAnswered);
    Assert.False(viewModel.IsEmptyResult);
    pending.SetResult(Page(total: 0, offset: 0, count: 0));
    await running;
  }

  [Fact]
  public async Task Clear_AfterAnEmptyAnswer_HasNotAnsweredAndIsNotEmpty()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 0, offset: 0, count: 0));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);

    viewModel.Clear();

    Assert.False(viewModel.HasAnswered);
    Assert.False(viewModel.IsEmptyResult);
  }

  [Theory]
  [InlineData(210L, "0.21 s")]
  [InlineData(1234L, "1.23 s")]
  [InlineData(10L, "0.01 s")]
  [InlineData(9L, "< 0.01 s")]
  [InlineData(0L, "< 0.01 s")]
  [InlineData(-5L, "< 0.01 s")]
  public void DescribeSearchTime_Milliseconds_ReturnsSeconds(long milliseconds, string expected)
  {
    Assert.Equal(expected, SearchViewModel.DescribeSearchTime(milliseconds));
  }

  [Fact]
  public async Task SearchCommand_Answer_ShowsTheTimeAndTheRowsMatchingPages()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchHit hit = new(Guid.NewGuid(), BundleId, 1, 7, MatchingPages: [new MatchingPage(Guid.NewGuid(), 2)], MatchingPageCount: 1);
    FakeTimeProvider time = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        time.Advance(TimeSpan.FromMilliseconds(210));
        return new SearchPage(1, 0, SearchViewModel.PageSize, [hit], TookMs: 20);
      });
    SearchViewModel viewModel = new(apiClient.Object, time, new MetadataLists(apiClient.Object, time), TestPreferences.Service()) { Query = " harbor " };

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal("0.21 s", viewModel.SearchTimeText);
    Assert.Equal("harbor", viewModel.AnsweredQuery);
    Assert.Equal("Matches on page 2", viewModel.Results[0].MatchingPagesText);
  }

  [Fact]
  public async Task SearchCommand_BlankQuery_ShowsTheTimeAndNoMatchingPages()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchHit hit = new(Guid.NewGuid(), BundleId, 1, 7, MatchingPages: [new MatchingPage(Guid.NewGuid(), 1)], MatchingPageCount: 1);
    AnswerAnySearch(apiClient, new SearchPage(1, 0, SearchViewModel.PageSize, [hit], TookMs: 3));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal("< 0.01 s", viewModel.SearchTimeText);
    Assert.False(viewModel.Results[0].HasMatchingPages);
    Assert.Equal(string.Empty, viewModel.AnsweredQuery);
  }

  [Fact]
  public async Task Clear_AfterAnAnswer_EmptiesTheTimeAndAnsweredQuery()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, new SearchPage(0, 0, SearchViewModel.PageSize, [], TookMs: 3));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "x" };
    await viewModel.SearchCommand.ExecuteAsync(null);

    viewModel.Clear();

    Assert.Null(viewModel.SearchTimeText);
    Assert.Equal(string.Empty, viewModel.AnsweredQuery);
  }

  [Fact]
  public async Task RefreshCommand_TextTypedAfterTheSearch_RepeatsTheSearchedQueryAndShowsTheNewAnswer()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 1, offset: 0, count: 1))
      .ReturnsAsync(Page(total: 2, offset: 0, count: 2));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "tax" };
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.Query = "typed but not searched";

    await viewModel.RefreshCommand.ExecuteAsync(null);

    Assert.Equal(2, viewModel.Results.Count);
    Assert.Equal("tax", viewModel.AnsweredQuery);
    Assert.Equal("typed but not searched", viewModel.Query);
  }

  [Fact]
  public async Task RefreshCommand_SelectedDocumentStillFound_StaysSelected()
  {
    SearchHit selected = Page(total: 1, offset: 0, count: 1).Hits[0] with { BundleId = Guid.NewGuid() };
    SearchHit added = selected with { BundleId = Guid.NewGuid() };
    SearchPage first = Page(total: 1, offset: 0, count: 1) with { Hits = [selected] };
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(first)
      .ReturnsAsync(first with { Total = 2, Hits = [added, selected] });
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.SelectedResult = viewModel.Results[0];

    await viewModel.RefreshCommand.ExecuteAsync(null);

    Assert.Same(viewModel.Results[1], viewModel.SelectedResult);
    Assert.True(viewModel.Preview.IsOpen);
  }

  [Fact]
  public async Task RefreshCommand_SelectedDocumentGone_ClearsTheSelection()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 1, offset: 0, count: 1))
      .ReturnsAsync(Page(total: 0, offset: 0, count: 0));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.SelectedResult = viewModel.Results[0];

    await viewModel.RefreshCommand.ExecuteAsync(null);

    Assert.Null(viewModel.SelectedResult);
    Assert.False(viewModel.Preview.IsOpen);
  }

  [Fact]
  public async Task RefreshCommand_AfterAFailedSearch_TriesItAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("Search is down."))
      .ReturnsAsync(Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "tax" };
    await viewModel.SearchCommand.ExecuteAsync(null);
    Assert.True(viewModel.RefreshCommand.CanExecute(null));

    await viewModel.RefreshCommand.ExecuteAsync(null);

    Assert.Null(viewModel.SearchError);
    Assert.Single(viewModel.Results);
  }

  [Fact]
  public async Task RefreshCommand_NewSearchWhileRefreshing_DropsTheRefreshsAnswer()
  {
    TaskCompletionSource<SearchPage> refresh = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 1, offset: 0, count: 1))
      .Returns(refresh.Task);
    apiClient.Setup(c => c.SearchAsync("invoice", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 3, offset: 0, count: 3));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service()) { Query = "tax" };
    await viewModel.SearchCommand.ExecuteAsync(null);
    Task refreshing = viewModel.RefreshCommand.ExecuteAsync(null);
    viewModel.Query = "invoice";

    await viewModel.SearchCommand.ExecuteAsync(null);
    refresh.SetResult(Page(total: 9, offset: 0, count: 9));
    await refreshing;

    Assert.Equal(3, viewModel.Results.Count);
    Assert.Equal("invoice", viewModel.AnsweredQuery);
  }

  [Fact]
  public async Task RefreshCommand_BeforeAnySearchAndAfterClear_IsDisabled()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerAnySearch(apiClient, Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object, Time, new MetadataLists(apiClient.Object, Time), TestPreferences.Service());
    Assert.False(viewModel.RefreshCommand.CanExecute(null));

    await viewModel.SearchCommand.ExecuteAsync(null);
    Assert.True(viewModel.RefreshCommand.CanExecute(null));

    viewModel.Clear();
    Assert.False(viewModel.RefreshCommand.CanExecute(null));
  }

  private static void AnswerAnySearch(Mock<IScriniumApiClient> apiClient, SearchPage page)
  {
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(page);
  }

  // A search started by a property change runs as the command's current execution.
  private static async Task WaitForSearchAsync(SearchViewModel viewModel)
  {
    if (viewModel.SearchCommand.ExecutionTask is Task task)
    {
      await task;
    }
  }

  private static SearchPage Page(long total, int offset, int count) =>
    new(total, offset, SearchViewModel.PageSize, Enumerable.Range(offset, count)
      .Select(i => new SearchHit(Guid.NewGuid(), BundleId, 1, (long)i))
      .ToList());
}