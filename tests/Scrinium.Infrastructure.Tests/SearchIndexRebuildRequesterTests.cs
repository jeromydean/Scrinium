using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Infrastructure.Tests;

public class SearchIndexRebuildRequesterTests
{
  private const string Live = "scrinium-20261201080000";
  private readonly Mock<ISearchIndexAdmin> _admin = new();
  private readonly Mock<ISearchIndexRebuildRepository> _rebuilds = new();

  public SearchIndexRebuildRequesterTests()
  {
    _admin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Live);
    _admin.Setup(a => a.GetSettingsAsync(Live, It.IsAny<CancellationToken>())).ReturnsAsync(new SearchIndexSettings(Live, 3, 2, "5s", null));
  }

  [Fact]
  public async Task RequestAsync_ValuesGiven_UsesThemAndTheLiveRefreshInterval()
  {
    await CreateRequester().RequestAsync(1, 0, TestContext.Current.CancellationToken);

    _rebuilds.Verify(r => r.RequestAsync(1, 0, "5s", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RequestAsync_NothingGiven_KeepsTheLiveIndexsSettings()
  {
    await CreateRequester().RequestAsync(null, null, TestContext.Current.CancellationToken);

    _rebuilds.Verify(r => r.RequestAsync(3, 2, "5s", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RequestAsync_OneActive_ReturnsNull()
  {
    Assert.Null(await CreateRequester().RequestAsync(null, null, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(0, 0)]
  [InlineData(1, -1)]
  public async Task RequestAsync_ShardsBelowOneOrNegativeReplicas_ThrowsArgumentOutOfRangeException(int shards, int replicas)
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CreateRequester().RequestAsync(shards, replicas, TestContext.Current.CancellationToken));
    _rebuilds.Verify(r => r.RequestAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  private SearchIndexRebuildRequester CreateRequester() => new(_admin.Object, _rebuilds.Object);
}