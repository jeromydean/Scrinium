using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-47: the search time shown for every search, and what its tooltip says.
public sealed class SearchTimingsTests
{
  private readonly FakeTimeProvider _time = new();
  private readonly Mock<IScriniumApiClient> _api = new();

  public SearchTimingsTests()
  {
    AnswerAfter(84);
    _api.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        _time.Advance(TimeSpan.FromMilliseconds(45));
        return new SearchFacets([], [], [], [], 0, new FacetHistogram("day", "UTC", []), 9);
      });
  }

  private void AnswerAfter(int milliseconds) =>
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, SearchFilters _, SearchSort _, int offset, int _, CancellationToken _) =>
      {
        _time.Advance(TimeSpan.FromMilliseconds(milliseconds));
        List<SearchHit> hits = Enumerable.Range(offset, 50).Select(i => new SearchHit(Guid.NewGuid(), Guid.NewGuid(), 1, i)).ToList();
        return new SearchPage(120, offset, SearchViewModel.PageSize, hits, TookMs: 21, IndexRoundTripMs: 38, ServerMs: 61);
      });

  private SearchViewModel Create() => new(_api.Object, _time, new MetadataLists(_api.Object, _time), TestPreferences.Service());

  [Fact]
  public void Describe_EveryTime_IndentsEachPartBelowWhatContainsIt()
  {
    Assert.Equal(
      """
      Total: 1,084 ms
         Server: 61 ms
            Search index, with its network: 38 ms
               Search index: 21 ms
      Filter counts: 45 ms
      """.ReplaceLineEndings("\n"),
      new SearchTimings(1084, 61, 38, 21, 45).Describe());
  }

  [Fact]
  public void Describe_IndexNotAskedAndNoCounts_LeavesTheirLinesOut()
  {
    Assert.Equal("Total: 12 ms\n   Server: 3 ms", new SearchTimings(12, 3, null, 0).Describe());
    Assert.Equal("Total: 12 ms", new SearchTimings(12, null, null, 0).Describe());
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task SearchCommand_NoText_ShowsTheTotalWithAndWithoutATag(bool byTag)
  {
    SearchViewModel search = Create();
    if (byTag)
    {
      search.Filters.AddTagFilter(Guid.NewGuid(), "Finance", "teal");
    }

    await search.SearchCommand.ExecuteAsync(null);
    await search.PendingFacets;

    Assert.Equal("0.08 s", search.SearchTimeText);
    Assert.Equal(new SearchTimings(84, 61, 38, 21, 45), search.Timings);
  }

  [Fact]
  public async Task SearchCommand_CountsStillLoading_AddsTheirTimeWhenTheyAnswer()
  {
    TaskCompletionSource<SearchFacets> counts = new();
    _api.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>())).Returns(counts.Task);
    SearchViewModel search = Create();
    await search.SearchCommand.ExecuteAsync(null);
    Assert.DoesNotContain("Filter counts", search.SearchTimeDetails, StringComparison.Ordinal);
    List<string?> changed = [];
    search.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    _time.Advance(TimeSpan.FromMilliseconds(70));
    counts.SetResult(new SearchFacets([], [], [], [], 0, new FacetHistogram("day", "UTC", []), 9));
    await search.PendingFacets;

    Assert.EndsWith("\nFilter counts: 70 ms", search.SearchTimeDetails, StringComparison.Ordinal);
    Assert.Contains(nameof(SearchViewModel.SearchTimeDetails), changed);
  }

  [Fact]
  public async Task SearchCommand_CountsFail_LeavesTheirTimeOut()
  {
    _api.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("Down."));
    SearchViewModel search = Create();

    await search.SearchCommand.ExecuteAsync(null);
    await search.PendingFacets;

    Assert.Null(search.Timings?.FilterCountsMs);
    Assert.Equal("0.08 s", search.SearchTimeText);
  }

  [Fact]
  public async Task LoadMoreCommand_AfterASearch_KeepsTheFirstPagesTime()
  {
    SearchViewModel search = Create();
    await search.SearchCommand.ExecuteAsync(null);
    await search.PendingFacets;
    AnswerAfter(500);

    await search.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(100, search.Results.Count);
    Assert.Equal(new SearchTimings(84, 61, 38, 21, 45), search.Timings);
  }

  [Fact]
  public async Task SearchCommand_WhilePendingAndAfterAFailure_ShowsNoTime()
  {
    SearchViewModel search = Create();
    await search.SearchCommand.ExecuteAsync(null);
    TaskCompletionSource<SearchPage> pending = new();
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(pending.Task);

    Task running = search.SearchCommand.ExecuteAsync(null);
    Assert.Null(search.SearchTimeText);
    Assert.Null(search.SearchTimeDetails);

    pending.SetException(new ScriniumApiException("Down."));
    await running;
    Assert.Null(search.SearchTimeText);
  }
}