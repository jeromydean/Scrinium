using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

public class SearchIndexConsumerTests
{
  private readonly Mock<IOutboxMessageHandler> _indexing = new();
  private readonly Mock<IOutboxMessageHandler> _removal = new();

  public SearchIndexConsumerTests()
  {
    _indexing.Setup(h => h.MessageType).Returns(OutboxMessageTypes.SheetIndexed);
    _removal.Setup(h => h.MessageType).Returns(OutboxMessageTypes.SheetRemoved);
  }

  [Fact]
  public void Name_Always_IsTheSearchIndexerSubscription()
  {
    Assert.Equal(OutboxSubscriptions.SearchIndexer, CreateConsumer().Name);
  }

  [Fact]
  public async Task HandleBatchAsync_MixedTypes_HandsEachPayloadToItsTypesHandlerAndSucceeds()
  {
    OutboxMessage indexed = new(Identity.New(), OutboxMessageTypes.SheetIndexed, "index-me");
    OutboxMessage removed = new(Identity.New(), OutboxMessageTypes.SheetRemoved, "remove-me");

    IReadOnlyList<DeliveryOutcome> outcomes = await CreateConsumer().HandleBatchAsync([indexed, removed], TestContext.Current.CancellationToken);

    _indexing.Verify(h => h.HandleAsync("index-me", It.IsAny<CancellationToken>()), Times.Once);
    _removal.Verify(h => h.HandleAsync("remove-me", It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal([DeliveryOutcome.Success(indexed.Id), DeliveryOutcome.Success(removed.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_OneHandlerThrows_FailsOnlyThatMessage()
  {
    OutboxMessage bad = new(Identity.New(), OutboxMessageTypes.SheetIndexed, "bad");
    OutboxMessage good = new(Identity.New(), OutboxMessageTypes.SheetIndexed, "good");
    _indexing.Setup(h => h.HandleAsync("bad", It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Source file missing."));

    IReadOnlyList<DeliveryOutcome> outcomes = await CreateConsumer().HandleBatchAsync([bad, good], TestContext.Current.CancellationToken);

    Assert.Equal([DeliveryOutcome.Failure(bad.Id, "Source file missing."), DeliveryOutcome.Success(good.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_TypeWithoutHandler_FailsThatMessage()
  {
    OutboxMessage removed = new(Identity.New(), OutboxMessageTypes.SheetRemoved, "{}");
    SearchIndexConsumer consumer = new([_indexing.Object]);

    IReadOnlyList<DeliveryOutcome> outcomes = await consumer.HandleBatchAsync([removed], TestContext.Current.CancellationToken);

    DeliveryOutcome outcome = Assert.Single(outcomes);
    Assert.False(outcome.Succeeded);
    Assert.Contains(OutboxMessageTypes.SheetRemoved, outcome.Error, StringComparison.Ordinal);
  }

  [Fact]
  public async Task HandleBatchAsync_EmptyBatch_ReturnsNoOutcomes()
  {
    IReadOnlyList<DeliveryOutcome> outcomes = await CreateConsumer().HandleBatchAsync([], TestContext.Current.CancellationToken);

    Assert.Empty(outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_HandlerCancelled_Propagates()
  {
    OutboxMessage message = new(Identity.New(), OutboxMessageTypes.SheetIndexed, "{}");
    _indexing.Setup(h => h.HandleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

    await Assert.ThrowsAsync<OperationCanceledException>(
      () => CreateConsumer().HandleBatchAsync([message], TestContext.Current.CancellationToken));
  }

  private SearchIndexConsumer CreateConsumer() => new([_indexing.Object, _removal.Object]);
}