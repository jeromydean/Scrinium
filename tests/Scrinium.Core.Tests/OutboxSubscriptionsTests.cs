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
  public void ConsumersOf_SearchIndexAdminEvent_IsKeptForTheLogWithNoConsumer(string type)
  {
    Assert.Empty(OutboxSubscriptions.Default.ConsumersOf(type));
  }
}