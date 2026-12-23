using Scrinium.Core.Constants;
using Scrinium.Core.Outbox;

namespace Scrinium.Core.Tests;

public sealed class OutboxSubscriptionsTests
{
  [Theory]
  [InlineData(OutboxMessageTypes.SearchIndexRebuildRequested)]
  [InlineData(OutboxMessageTypes.SearchIndexRebuildCancelled)]
  [InlineData(OutboxMessageTypes.SearchIndexRebuildFinished)]
  [InlineData(OutboxMessageTypes.SearchIndexSettingsChanged)]
  [InlineData(OutboxMessageTypes.OutboxDeliveriesRetried)]
  public void ConsumersOf_SearchIndexAdminEvent_IsKeptForTheLogWithNoConsumer(string type)
  {
    Assert.Empty(OutboxSubscriptions.Default.ConsumersOf(type));
  }

  [Fact]
  public void Consumers_Default_ListsTheSearchIndexerOnce()
  {
    Assert.Equal([OutboxSubscriptions.SearchIndexer], OutboxSubscriptions.Default.Consumers);
  }
}