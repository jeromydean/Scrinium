using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class OutboxMessageTests
{
  private static readonly OutboxSubscriptions TestSubscriptions = new(new Dictionary<string, IReadOnlyList<string>>
  {
    ["Fanned"] = ["indexer", "audit"],
    ["LogOnly"] = [],
  });

  [Fact]
  public void Constructor_TypeWithTwoConsumers_CreatesOnePendingDeliveryPerConsumer()
  {
    Identity id = Identity.New();

    OutboxMessage message = new(id, "Fanned", "{}", TestSubscriptions);

    Assert.Equal(["indexer", "audit"], message.Deliveries.Select(d => d.Consumer));
    Assert.All(message.Deliveries, d =>
    {
      Assert.Equal(id, d.MessageId);
      Assert.Equal(message.CreatedAt, d.CreatedAt);
      Assert.Equal(0, d.Attempts);
      Assert.Null(d.ProcessedAt);
      Assert.Null(d.LockedBy);
      Assert.Null(d.LockedUntil);
    });
  }

  [Fact]
  public void Constructor_TypeWithNoConsumers_CreatesNoDeliveries()
  {
    OutboxMessage message = new(Identity.New(), "LogOnly", "{}", TestSubscriptions);

    Assert.Empty(message.Deliveries);
  }

  [Fact]
  public void Constructor_UnknownType_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new OutboxMessage(Identity.New(), "Typo", "{}", TestSubscriptions));
  }

  [Theory]
  [InlineData(OutboxMessageTypes.SheetIndexed)]
  [InlineData(OutboxMessageTypes.SheetRemoved)]
  public void Constructor_DefaultSubscriptions_SendsSheetEventsToSearchIndexer(string type)
  {
    OutboxMessage message = new(Identity.New(), type, "{}");

    OutboxDelivery delivery = Assert.Single(message.Deliveries);
    Assert.Equal(OutboxSubscriptions.SearchIndexer, delivery.Consumer);
  }

  [Fact]
  public void Constructor_DefaultSubscriptionsUnknownType_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new OutboxMessage(Identity.New(), "Unknown", "{}"));
  }
}