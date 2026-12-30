using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class ResultThumbnailLoaderTests
{
  [Fact]
  public async Task Show_UncachedRow_FetchesAndShowsItsImage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid id, CancellationToken _) => id.ToByteArray());
    using ResultThumbnailLoader loader = new(apiClient.Object);
    SearchResultItem row = Row();

    loader.Show(row);
    await loader.WhenIdleAsync();

    Assert.Equal(row.SheetId.ToByteArray(), row.Image);
    Assert.Equal(1, loader.CachedCount);
  }

  [Fact]
  public async Task Show_TenRows_FetchesEightAtOnceAndTheNewestWaitingNext()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Dictionary<Guid, TaskCompletionSource<byte[]>> gates = new();
    List<Guid> calls = [];
    TaskCompletionSource ninthCall = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool released = false;
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Returns((Guid id, CancellationToken _) =>
      {
        lock (calls)
        {
          calls.Add(id);
          if (calls.Count == 9)
          {
            ninthCall.SetResult();
          }

          if (released)
          {
            return Task.FromResult<byte[]>([1]);
          }

          TaskCompletionSource<byte[]> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
          gates[id] = gate;
          return gate.Task;
        }
      });
    using ResultThumbnailLoader loader = new(apiClient.Object);
    List<SearchResultItem> rows = Enumerable.Range(0, 10).Select(_ => Row()).ToList();

    rows.ForEach(loader.Show);
    Assert.Equal(rows.Take(8).Select(r => r.SheetId), calls);
    gates[rows[0].SheetId].SetResult([1]);
    await ninthCall.Task;

    Assert.Equal(rows[9].SheetId, calls[8]);

    // Lets the rest finish, including the row still waiting (it starts once a slot frees).
    List<TaskCompletionSource<byte[]>> open;
    lock (calls)
    {
      released = true;
      open = gates.Values.ToList();
    }

    open.ForEach(g => g.TrySetResult([1]));
    await loader.WhenIdleAsync();
    Assert.All(rows, r => Assert.Equal([1], r.Image));
  }

  [Fact]
  public async Task Hide_BeforeItsFetchStarts_SkipsTheFetch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    TaskCompletionSource<byte[]> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(gate.Task);
    using ResultThumbnailLoader loader = new(apiClient.Object);
    List<SearchResultItem> rows = Enumerable.Range(0, ResultThumbnailLoader.Concurrency + 1).Select(_ => Row()).ToList();
    rows.ForEach(loader.Show);

    SearchResultItem waiting = rows[^1];
    loader.Hide(waiting);
    gate.SetResult([1]);
    await loader.WhenIdleAsync();

    apiClient.Verify(c => c.GetThumbnailAsync(waiting.SheetId, It.IsAny<CancellationToken>()), Times.Never);
    Assert.Null(waiting.Image);
  }

  [Fact]
  public async Task Hide_DuringItsFetch_CancelsItAndShowsNoImage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    CancellationToken seen = default;
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Returns(async (Guid _, CancellationToken ct) =>
      {
        seen = ct;
        await Task.Delay(Timeout.Infinite, ct);
        return [1];
      });
    using ResultThumbnailLoader loader = new(apiClient.Object);
    SearchResultItem row = Row();
    loader.Show(row);

    loader.Hide(row);
    await loader.WhenIdleAsync();

    Assert.True(seen.IsCancellationRequested);
    Assert.Null(row.Image);
    Assert.False(row.HasFailed);
    Assert.Equal(0, loader.CachedCount);
  }

  [Fact]
  public async Task Hide_AfterItsImageLoaded_LetsGoOfTheImage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    using ResultThumbnailLoader loader = new(apiClient.Object);
    SearchResultItem row = Row();
    loader.Show(row);
    await loader.WhenIdleAsync();

    loader.Hide(row);

    Assert.Null(row.Image);
  }

  [Fact]
  public async Task Show_AgainAfterHide_UsesTheCacheWithoutFetching()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([7]);
    using ResultThumbnailLoader loader = new(apiClient.Object);
    SearchResultItem row = Row();
    loader.Show(row);
    await loader.WhenIdleAsync();
    loader.Hide(row);

    loader.Show(row);

    Assert.Equal([7], row.Image);
    apiClient.Verify(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Show_AgainAfterHideDuringItsFetch_FetchesAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    TaskCompletionSource<byte[]> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
    apiClient.SetupSequence(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Returns(first.Task)
      .ReturnsAsync([2]);
    using ResultThumbnailLoader loader = new(apiClient.Object);
    SearchResultItem row = Row();
    loader.Show(row);
    loader.Hide(row);

    loader.Show(row);
    first.SetResult([1]);
    await loader.WhenIdleAsync();

    Assert.Equal([2], row.Image);
  }

  [Fact]
  public async Task Show_MoreRowsThanTheCacheHolds_FetchesTheOldestAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    using ResultThumbnailLoader loader = new(apiClient.Object);
    List<SearchResultItem> rows = Enumerable.Range(0, ResultThumbnailLoader.CacheCapacity + 1).Select(_ => Row()).ToList();
    foreach (SearchResultItem row in rows)
    {
      loader.Show(row);
      await loader.WhenIdleAsync();
      loader.Hide(row);
    }

    loader.Show(rows[0]);
    await loader.WhenIdleAsync();

    Assert.Equal(ResultThumbnailLoader.CacheCapacity, loader.CachedCount);
    apiClient.Verify(c => c.GetThumbnailAsync(rows[0].SheetId, It.IsAny<CancellationToken>()), Times.Exactly(2));
    Guid newest = rows[^1].SheetId;
    apiClient.Verify(c => c.GetThumbnailAsync(newest, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Show_FetchFails_SetsHasFailedAndDoesNotRetry()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The thumbnail could not be loaded."));
    using ResultThumbnailLoader loader = new(apiClient.Object);
    SearchResultItem row = Row();
    loader.Show(row);
    await loader.WhenIdleAsync();
    loader.Hide(row);

    loader.Show(row);
    await loader.WhenIdleAsync();

    Assert.True(row.HasFailed);
    Assert.Null(row.Image);
    apiClient.Verify(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Reset_DuringAFetch_DropsTheLateImage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    TaskCompletionSource<byte[]> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(gate.Task);
    using ResultThumbnailLoader loader = new(apiClient.Object);
    SearchResultItem row = Row();
    loader.Show(row);

    loader.Reset();
    gate.SetResult([1]);
    await loader.WhenIdleAsync();

    Assert.Null(row.Image);
    Assert.Equal(0, loader.CachedCount);
  }

  [Fact]
  public async Task ResetAndClearCache_AfterLoading_EmptiesTheCache()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    using ResultThumbnailLoader loader = new(apiClient.Object);
    SearchResultItem row = Row();
    loader.Show(row);
    await loader.WhenIdleAsync();

    loader.ResetAndClearCache();

    Assert.Equal(0, loader.CachedCount);
    Assert.False(loader.TryGetCached(row.SheetId, out _));
  }

  [Fact]
  public void Constructor_NullApiClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new ResultThumbnailLoader(null!)); // null! tests the guard.
  }

  [Fact]
  public void Show_NullItem_ThrowsArgumentNullException()
  {
    using ResultThumbnailLoader loader = new(new Mock<IScriniumApiClient>().Object);

    Assert.Throws<ArgumentNullException>(() => loader.Show(null!)); // null! tests the guard.
  }

  private static SearchResultItem Row() => new("Document 1", "Sheet 1", Guid.NewGuid(), Guid.NewGuid());
}