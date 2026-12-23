using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Search;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

public class SearchIndexerGateTests
{
  private readonly SearchMappingState _mapping = new();
  private readonly Mock<ISearchIndexRebuildRepository> _rebuilds = new();

  [Fact]
  public void Consumer_Always_IsTheSearchIndexer()
  {
    Assert.Equal(OutboxSubscriptions.SearchIndexer, CreateGate().Consumer);
  }

  [Fact]
  public async Task IsOpenAsync_MappingNotCheckedYet_IsClosed()
  {
    Assert.False(await CreateGate().IsOpenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IsOpenAsync_MappingUpToDate_IsOpenWithoutReadingRebuilds()
  {
    _mapping.SetUpToDate();

    Assert.True(await CreateGate().IsOpenAsync(TestContext.Current.CancellationToken));
    _rebuilds.Verify(r => r.GetActiveAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData(SearchIndexRebuildState.Building, true)]
  [InlineData(SearchIndexRebuildState.Finishing, true)]
  [InlineData(SearchIndexRebuildState.Requested, false)]
  public async Task IsOpenAsync_MappingOutOfDate_IsOpenOnlyWhileARebuildWritesItsTarget(SearchIndexRebuildState state, bool open)
  {
    _mapping.SetOutOfDate("Field 'x' changed.");
    _rebuilds.Setup(r => r.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(TestRebuilds.InState(state));

    Assert.Equal(open, await CreateGate().IsOpenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IsOpenAsync_MappingOutOfDateAndNoRebuild_IsClosed()
  {
    _mapping.SetOutOfDate("Field 'x' changed.");

    Assert.False(await CreateGate().IsOpenAsync(TestContext.Current.CancellationToken));
  }

  private SearchIndexerGate CreateGate() => new(_mapping, _rebuilds.Object);
}