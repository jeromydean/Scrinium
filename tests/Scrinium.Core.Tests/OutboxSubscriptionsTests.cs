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
  [InlineData(OutboxMessageTypes.ServiceInstancesRemoved)]
  [InlineData(OutboxMessageTypes.TagDefinitionChanged)]
  [InlineData(OutboxMessageTypes.DocumentTypeDefinitionChanged)]
  [InlineData(OutboxMessageTypes.StatusDefinitionChanged)]
  [InlineData(OutboxMessageTypes.BundlePropertiesChanged)]
  [InlineData(OutboxMessageTypes.BundleTagged)]
  [InlineData(OutboxMessageTypes.BundleUntagged)]
  public void ConsumersOf_SearchIndexAdminEvent_IsKeptForTheLogWithNoConsumer(string type)
  {
    Assert.Empty(OutboxSubscriptions.Default.ConsumersOf(type));
  }

  [Fact]
  public void Consumers_Default_ListsEachConsumerOnceInNameOrder()
  {
    Assert.Equal([OutboxSubscriptions.AccessTagReapply, OutboxSubscriptions.SearchIndexer], OutboxSubscriptions.Default.Consumers);
  }
}