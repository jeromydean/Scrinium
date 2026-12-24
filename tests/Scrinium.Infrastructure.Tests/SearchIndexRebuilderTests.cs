using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Infrastructure.Tests;

public class SearchIndexRebuilderTests
{
  private const string Worker = "command-1";
  private const string Live = "scrinium-20261201080000";
  private readonly Mock<ISearchIndexRebuildRepository> _rebuilds = new();
  private readonly Mock<ISearchIndexAdmin> _admin = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));

  public SearchIndexRebuilderTests()
  {
    _admin.Setup(a => a.AliasName).Returns("scrinium");
    _admin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Live);
    _admin.Setup(a => a.GetSettingsAsync(Live, It.IsAny<CancellationToken>())).ReturnsAsync(new SearchIndexSettings(Live, 3, 2, "5s", null));
  }

  [Fact]
  public async Task RebuildAsync_NoneActive_RequestsOneWithTheLiveSettingsAndRunsIt()
  {
    SearchIndexRebuild requested = TestRebuilds.InState(SearchIndexRebuildState.Requested);
    requested.RequestCancel();
    SetupRequest(requested);
    _rebuilds.Setup(r => r.ClaimAsync(Worker, SearchIndexRebuildRunner.Lease, It.IsAny<CancellationToken>())).ReturnsAsync(requested);
    SearchIndexRebuild ended = Ended(requested.Id);
    _rebuilds.Setup(r => r.GetAsync(requested.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ended);

    SearchIndexRebuild result = await CreateRebuilder().RebuildAsync(Worker, TestContext.Current.CancellationToken);

    Assert.Same(ended, result);
    _rebuilds.Verify(r => r.RequestAsync(3, 2, "5s", It.IsAny<CancellationToken>()), Times.Once);

    // The runner ran it (it was cancelled before it started, so it only ends it).
    _rebuilds.Verify(r => r.FinishAsync(requested.Id, Worker, SearchIndexRebuildState.Cancelled, null, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RebuildAsync_NoLiveIndex_RequestsWithTheFallbackSettings()
  {
    _admin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
    SearchIndexRebuild requested = TestRebuilds.InState(SearchIndexRebuildState.Requested);
    requested.RequestCancel();
    SetupRequest(requested);
    _rebuilds.Setup(r => r.ClaimAsync(Worker, SearchIndexRebuildRunner.Lease, It.IsAny<CancellationToken>())).ReturnsAsync(requested);
    _rebuilds.Setup(r => r.GetAsync(requested.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Ended(requested.Id));

    await CreateRebuilder().RebuildAsync(Worker, TestContext.Current.CancellationToken);

    _rebuilds.Verify(r => r.RequestAsync(1, 0, "1s", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RebuildAsync_OneAlreadyActive_JoinsItAndFollowsItWhenAnotherProcessHoldsIt()
  {
    SearchIndexRebuild active = TestRebuilds.InState(SearchIndexRebuildState.Building);
    _rebuilds.Setup(r => r.RequestAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((SearchIndexRebuild?)null);
    _rebuilds.Setup(r => r.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(active);
    SearchIndexRebuild ended = Ended(active.Id);
    _rebuilds.Setup(r => r.GetAsync(active.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ended);

    Task<SearchIndexRebuild> running = CreateRebuilder().RebuildAsync(Worker, TestContext.Current.CancellationToken);
    while (!running.IsCompleted)
    {
      _time.Advance(SearchIndexRebuilder.FollowInterval);
      await Task.WhenAny(running, Task.Delay(10, TestContext.Current.CancellationToken));
    }

    Assert.Same(ended, await running);
    _rebuilds.Verify(r => r.FinishAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<SearchIndexRebuildState>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task RebuildAsync_BlankWorker_ThrowsArgumentException()
  {
    await Assert.ThrowsAsync<ArgumentException>(() => CreateRebuilder().RebuildAsync(" ", TestContext.Current.CancellationToken));
  }

  private void SetupRequest(SearchIndexRebuild requested) =>
    _rebuilds.Setup(r => r.RequestAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(requested);

  private static SearchIndexRebuild Ended(Identity id)
  {
    SearchIndexRebuild rebuild = SearchIndexRebuild.Request(id, 1, 0, "1s", Identity.FromGuid(Guid.NewGuid()), TestRebuilds.RequestedAt);
    rebuild.Finish(SearchIndexRebuildState.Done, null, TestRebuilds.RequestedAt.AddMinutes(1));
    return rebuild;
  }

  private SearchIndexRebuilder CreateRebuilder()
  {
    SearchIndexRebuildRunner runner = new(
      _rebuilds.Object,
      new Mock<ISearchRebuildSource>().Object,
      new Mock<ISheetRepository>().Object,
      new Mock<IBundleRepository>().Object,
      new SheetIndexEntryBuilder(new Mock<ISourceFileRepository>().Object, new Mock<ISheetRepository>().Object),
      new Mock<ISearchService>().Object,
      _admin.Object,
      new Mock<IIndexWriteLock>().Object,
      new CurrentWork(),
      _time,
      NullLogger<SearchIndexRebuildRunner>.Instance);
    return new SearchIndexRebuilder(new SearchIndexRebuildRequester(_admin.Object, _rebuilds.Object), _rebuilds.Object, runner, _time, NullLogger<SearchIndexRebuilder>.Instance);
  }
}