using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public class SearchViewModelTests
{
  private static readonly Guid RootId = Guid.Parse("22222222-2222-2222-2222-222222222222");

  [Fact]
  public async Task SearchCommand_FirstPage_FillsResultsAndTotal()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("invoice", It.IsAny<SearchFilters>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 120, offset: 0, count: 50));
    SearchViewModel viewModel = new(apiClient.Object) { Query = "  invoice " };

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal(50, viewModel.Results.Count);
    Assert.Equal(120, viewModel.Total);
    Assert.Equal("Document 0", viewModel.Results[0].Title);
    Assert.False(viewModel.IsSearching);
    Assert.Null(viewModel.SearchError);
    Assert.Equal("50 of 120 shown", viewModel.ResultSummary);
  }

  [Fact]
  public async Task SearchCommand_Always_SearchesWithoutFiltersUntilUi9AddsControls()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object) { Query = "invoice" };

    await viewModel.SearchCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync("invoice", SearchFilters.None, 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SearchCommand_WhilePending_IsSearchingAndNoSummary()
  {
    TaskCompletionSource<SearchPage> pending = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(pending.Task);
    SearchViewModel viewModel = new(apiClient.Object);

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
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), 50, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 50, count: 20));
    SearchViewModel viewModel = new(apiClient.Object) { Query = "tax" };
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(70, viewModel.Results.Count);
    Assert.Equal("Document 50", viewModel.Results[50].Title);
    Assert.Equal("70 of 70 shown", viewModel.ResultSummary);
    Assert.False(viewModel.IsLoadingMore);
  }

  [Fact]
  public async Task LoadMoreCommand_QueryChangedAfterSearch_KeepsLoadingTheSearchedQuery()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), 50, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 70, offset: 50, count: 20));
    SearchViewModel viewModel = new(apiClient.Object) { Query = "tax" };
    await viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.Query = "typed but not searched";

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(70, viewModel.Results.Count);
  }

  [Fact]
  public async Task LoadMoreCommand_EverythingLoaded_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 3, offset: 0, count: 3));
    SearchViewModel viewModel = new(apiClient.Object);
    await viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(3, viewModel.Results.Count);
  }

  [Fact]
  public async Task LoadMoreCommand_BeforeAnySearch_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchViewModel viewModel = new(apiClient.Object);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task LoadMoreCommand_WhileSearching_DoesNothing()
  {
    TaskCompletionSource<SearchPage> second = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 100, offset: 0, count: 50))
      .Returns(second.Task);
    SearchViewModel viewModel = new(apiClient.Object);
    await viewModel.SearchCommand.ExecuteAsync(null);
    Task searching = viewModel.SearchCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 50, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    second.SetResult(Page(total: 100, offset: 0, count: 50));
    await searching;
  }

  [Fact]
  public async Task LoadMoreCommand_WhileLoadingMore_DoesNotStartASecondLoad()
  {
    TaskCompletionSource<SearchPage> more = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 200, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 50, 50, It.IsAny<CancellationToken>())).Returns(more.Task);
    SearchViewModel viewModel = new(apiClient.Object);
    await viewModel.SearchCommand.ExecuteAsync(null);
    Task loading = viewModel.LoadMoreCommand.ExecuteAsync(null);
    Assert.True(viewModel.IsLoadingMore);

    viewModel.LoadMoreCommand.Execute(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 50, 50, It.IsAny<CancellationToken>()), Times.Once);
    more.SetResult(Page(total: 200, offset: 50, count: 50));
    await loading;
    Assert.Equal(100, viewModel.Results.Count);
  }

  [Fact]
  public async Task LoadMoreCommand_NextOffsetOverTheApiLimit_DoesNothingAndSummarySaysSo()
  {
    // Pages of 50 up to offset 10000 load 10050 results; the next offset (10050) is over the limit.
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<int>(), 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, SearchFilters _, int offset, int _, CancellationToken _) => Page(total: 20_000, offset: offset, count: 50));
    SearchViewModel viewModel = new(apiClient.Object);
    await viewModel.SearchCommand.ExecuteAsync(null);
    for (int i = 0; i < 200; i++)
    {
      await viewModel.LoadMoreCommand.ExecuteAsync(null);
    }

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(10_050, viewModel.Results.Count);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 10_000, 50, It.IsAny<CancellationToken>()), Times.Once);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 10_050, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.Equal("10050 of 20000 shown (showing the first 10,000)", viewModel.ResultSummary);
  }

  [Fact]
  public async Task LoadMoreCommand_ApiError_SetsSearchErrorAndKeepsTheLoadedResults()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 100, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 50, 50, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API cannot be reached."));
    SearchViewModel viewModel = new(apiClient.Object);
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
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 100, offset: 0, count: 50));
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 50, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 100, offset: 50, count: 0));
    SearchViewModel viewModel = new(apiClient.Object);
    await viewModel.SearchCommand.ExecuteAsync(null);
    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    await viewModel.LoadMoreCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 50, 50, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("50 of 50 shown", viewModel.ResultSummary);
  }

  [Fact]
  public async Task SearchCommand_SecondSearchWhileFirstPending_DropsTheFirstAnswer()
  {
    TaskCompletionSource<SearchPage> first = new();
    TaskCompletionSource<SearchPage> second = new();
    List<CancellationToken> tokens = [];
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync("old", It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>()))
      .Callback((string _, SearchFilters _, int _, int _, CancellationToken ct) => tokens.Add(ct))
      .Returns(first.Task);
    apiClient.Setup(c => c.SearchAsync("new", It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).Returns(second.Task);
    SearchViewModel viewModel = new(apiClient.Object) { Query = "old" };

    Task firstRun = viewModel.SearchCommand.ExecuteAsync(null);
    viewModel.Query = "new";
    Task secondRun = viewModel.SearchCommand.ExecuteAsync(null);
    second.SetResult(new SearchPage(1, 0, 50, [new SearchHit(Guid.NewGuid(), RootId, 0, 2)]));
    await secondRun;
    first.SetResult(new SearchPage(9, 0, 50, [new SearchHit(Guid.NewGuid(), RootId, 0, 1)]));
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
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(Page(total: 5, offset: 0, count: 5))
      .ThrowsAsync(new ScriniumApiException("Sign in again: the API didn't accept your sign-in."));
    SearchViewModel viewModel = new(apiClient.Object);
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
    apiClient.SetupSequence(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached."))
      .ReturnsAsync(Page(total: 1, offset: 0, count: 1));
    SearchViewModel viewModel = new(apiClient.Object);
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
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 80, offset: 0, count: 50));
    SearchViewModel viewModel = new(apiClient.Object) { Query = "tax" };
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
  public async Task Clear_WhileSearchPending_DropsTheAnswer()
  {
    TaskCompletionSource<SearchPage> pending = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).Returns(pending.Task);
    SearchViewModel viewModel = new(apiClient.Object);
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
  [InlineData(1, 1, "1 of 1 shown")]
  [InlineData(50, 1234, "50 of 1234 shown")]
  [InlineData(10_000, 20_000, "10000 of 20000 shown")]
  [InlineData(10_050, 20_000, "10050 of 20000 shown (showing the first 10,000)")]
  [InlineData(10_050, 10_050, "10050 of 10050 shown")]
  public void Summarize_Counts_ReturnsTheSentence(int shown, long total, string expected)
  {
    Assert.Equal(expected, SearchViewModel.Summarize(shown, total));
  }

  [Fact]
  public async Task SearchCommand_NoMatches_SummarySaysNoDocumentsFound()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(Page(total: 0, offset: 0, count: 0));
    SearchViewModel viewModel = new(apiClient.Object);

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Equal("No documents found.", viewModel.ResultSummary);
  }

  [Fact]
  public async Task SearchCommand_HitWithoutNumberOnTheFirstPage_ShowsDocumentQuestionMarkAndPage1()
  {
    Guid sheetId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), 0, 50, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(2, 0, 50, [new SearchHit(sheetId, RootId, 0, null), new SearchHit(Guid.NewGuid(), RootId, 4, 10423)]));
    SearchViewModel viewModel = new(apiClient.Object);

    await viewModel.SearchCommand.ExecuteAsync(null);

    Assert.Collection(
      viewModel.Results,
      r => Assert.Equal(new SearchResultItem("Document ?", "Page 1", sheetId, RootId), r),
      r => Assert.Equal(("Document 10423", "Page 5"), (r.Title, r.Detail)));
  }

  [Fact]
  public void Constructor_NullApiClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SearchViewModel(null!)); // null! tests the guard.
  }

  private static SearchPage Page(long total, int offset, int count) =>
    new(total, offset, SearchViewModel.PageSize, Enumerable.Range(offset, count)
      .Select(i => new SearchHit(Guid.NewGuid(), RootId, 0, (long)i))
      .ToList());
}