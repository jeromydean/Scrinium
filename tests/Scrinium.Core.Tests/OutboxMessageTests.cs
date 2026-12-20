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

  private static readonly DateTime CreatedAt = new(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

  [Fact]
  public void Constructor_TypeWithTwoConsumers_CreatesOnePendingDeliveryPerConsumer()
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());

    OutboxMessage message = new(id, "Fanned", "{}", CreatedAt, TestSubscriptions);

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
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), "LogOnly", "{}", CreatedAt, TestSubscriptions);

    Assert.Empty(message.Deliveries);
  }

  [Fact]
  public void Constructor_UnknownType_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), "Typo", "{}", CreatedAt, TestSubscriptions));
  }

  [Theory]
  [InlineData(OutboxMessageTypes.SheetIndexed)]
  [InlineData(OutboxMessageTypes.SheetRemoved)]
  [InlineData(OutboxMessageTypes.BundleIndexed)]
  public void Constructor_DefaultSubscriptions_SendsIndexEventsToSearchIndexer(string type)
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), type, "{}", CreatedAt);

    OutboxDelivery delivery = Assert.Single(message.Deliveries);
    Assert.Equal(OutboxSubscriptions.SearchIndexer, delivery.Consumer);
  }

  [Fact]
  public void Constructor_DefaultSubscriptionsUnknownType_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), "Unknown", "{}", CreatedAt));
  }

  [Fact]
  public void Constructor_UtcCreatedAt_StoresIt()
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), "Fanned", "{}", CreatedAt, TestSubscriptions);

    Assert.Equal(CreatedAt, message.CreatedAt);
    Assert.Equal(DateTimeKind.Utc, message.CreatedAt.Kind);
  }

  [Fact]
  public void Constructor_UtcCreatedAt_GivesEachDeliveryTheSameTime()
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), "Fanned", "{}", CreatedAt, TestSubscriptions);

    Assert.Equal(2, message.Deliveries.Count);
    Assert.All(message.Deliveries, d => Assert.Equal(CreatedAt, d.CreatedAt));
  }

  [Theory]
  [InlineData(DateTimeKind.Local)]
  [InlineData(DateTimeKind.Unspecified)]
  public void Constructor_CreatedAtNotUtc_ThrowsArgumentException(DateTimeKind kind)
  {
    DateTime createdAt = DateTime.SpecifyKind(CreatedAt, kind);

    ArgumentException exception = Assert.Throws<ArgumentException>(
      () => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, "{}", createdAt));

    Assert.Equal("createdAt", exception.ParamName);
  }
}