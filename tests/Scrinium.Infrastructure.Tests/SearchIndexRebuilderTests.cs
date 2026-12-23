using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Audit;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Infrastructure.Tests;

public class SearchIndexRebuilderTests
{
  private readonly Mock<ISearchSchemaInitializer> _schema = new(MockBehavior.Strict);
  private readonly Mock<IOutboxRepository> _outbox = new(MockBehavior.Strict);

  [Fact]
  public async Task RebuildAsync_ResetSucceeds_ResetsThenQueuesEverySheetAsTheSystemActorAndReturnsTheCount()
  {
    List<string> calls = [];
    _schema.Setup(s => s.ResetAsync(It.IsAny<CancellationToken>()))
      .Callback(() => calls.Add("reset"))
      .Returns(Task.CompletedTask);
    _outbox.Setup(o => o.AddIndexMessagesForAllAsync(SearchIndexRebuilder.BatchSize, TestActors.System, It.IsAny<CancellationToken>()))
      .Callback(() => calls.Add("queue"))
      .ReturnsAsync(42);

    int queued = await CreateRebuilder().RebuildAsync(TestContext.Current.CancellationToken);

    Assert.Equal(42, queued);
    Assert.Equal(["reset", "queue"], calls);
  }

  [Fact]
  public async Task RebuildAsync_ResetFails_QueuesNothingAndRethrows()
  {
    _schema.Setup(s => s.ResetAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("search index down"));

    await Assert.ThrowsAsync<HttpRequestException>(() => CreateRebuilder().RebuildAsync(TestContext.Current.CancellationToken));

    _outbox.Verify(o => o.AddIndexMessagesForAllAsync(It.IsAny<int>(), It.IsAny<Actor>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void BatchSize_Always_IsOneThousand()
  {
    Assert.Equal(1000, SearchIndexRebuilder.BatchSize);
  }

  [Fact]
  public void Constructor_NullDependency_ThrowsArgumentNullException()
  {
    // null! tests the guards.
    Assert.Throws<ArgumentNullException>(() => new SearchIndexRebuilder(null!, _outbox.Object, TestActors.PersonOrigin, NullLogger<SearchIndexRebuilder>.Instance));
    Assert.Throws<ArgumentNullException>(() => new SearchIndexRebuilder(_schema.Object, null!, TestActors.PersonOrigin, NullLogger<SearchIndexRebuilder>.Instance));
    Assert.Throws<ArgumentNullException>(() => new SearchIndexRebuilder(_schema.Object, _outbox.Object, null!, NullLogger<SearchIndexRebuilder>.Instance));
    Assert.Throws<ArgumentNullException>(() => new SearchIndexRebuilder(_schema.Object, _outbox.Object, TestActors.PersonOrigin, null!));
  }

  private SearchIndexRebuilder CreateRebuilder() =>
    new(_schema.Object, _outbox.Object, new FixedRequestOrigin(TestActors.System), NullLogger<SearchIndexRebuilder>.Instance);
}