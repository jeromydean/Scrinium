using Scrinium.Core.Audit;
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

    OutboxMessage message = new(id, "Fanned", "{}", CreatedAt, TestActors.System, CreatedAt, TestSubscriptions);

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
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), "LogOnly", "{}", CreatedAt, TestActors.System, CreatedAt, TestSubscriptions);

    Assert.Empty(message.Deliveries);
  }

  [Fact]
  public void Constructor_UnknownType_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), "Typo", "{}", CreatedAt, TestActors.System, CreatedAt, TestSubscriptions));
  }

  [Theory]
  [InlineData(OutboxMessageTypes.SheetIndexed)]
  [InlineData(OutboxMessageTypes.SheetRemoved)]
  [InlineData(OutboxMessageTypes.BundleIndexed)]
  public void Constructor_DefaultSubscriptions_SendsIndexEventsToSearchIndexer(string type)
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), type, "{}", CreatedAt, TestActors.System, CreatedAt);

    OutboxDelivery delivery = Assert.Single(message.Deliveries);
    Assert.Equal(OutboxSubscriptions.SearchIndexer, delivery.Consumer);
  }

  [Fact]
  public void Constructor_DefaultSubscriptionsUnknownType_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), "Unknown", "{}", CreatedAt, TestActors.System, CreatedAt));
  }

  [Fact]
  public void Constructor_UtcCreatedAt_StoresIt()
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), "Fanned", "{}", CreatedAt, TestActors.System, CreatedAt, TestSubscriptions);

    Assert.Equal(CreatedAt, message.CreatedAt);
    Assert.Equal(DateTimeKind.Utc, message.CreatedAt.Kind);
  }

  [Fact]
  public void Constructor_UtcCreatedAt_GivesEachDeliveryTheSameTime()
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), "Fanned", "{}", CreatedAt, TestActors.System, CreatedAt, TestSubscriptions);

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
      () => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, "{}", createdAt, TestActors.System, createdAt));

    Assert.Equal("createdAt", exception.ParamName);
  }

  [Fact]
  public void Constructor_PersonActor_RecordsWhoWhenAndFromWhere()
  {
    DateTimeOffset occurredAt = new(2026, 12, 20, 10, 30, 0, TimeSpan.FromHours(2));

    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.BundleAccessChanged, "{}", CreatedAt, TestActors.Person, occurredAt);

    Assert.Equal(
      (TestActors.Person.PrincipalId, ActorKind.User, "scrinium-desktop", "192.0.2.10"),
      (message.ActorPrincipalId, message.ActorKind, message.ClientId, message.IpAddress));
    Assert.Equal(occurredAt, message.OccurredAt);
    Assert.Equal(TimeSpan.Zero, message.OccurredAt.Offset);
    Assert.Equal(CreatedAt, message.CreatedAt);
  }

  [Fact]
  public void Constructor_SystemActor_HasNoClientOrAddress()
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, "{}", CreatedAt, TestActors.System, CreatedAt);

    Assert.Equal((ActorKind.System, (string?)null, (string?)null), (message.ActorKind, message.ClientId, message.IpAddress));
  }

  [Fact]
  public void Constructor_NullActor_ThrowsArgumentNullException()
  {
    // null! tests the guard.
    ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
      () => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, "{}", CreatedAt, null!, CreatedAt));

    Assert.Equal("actor", exception.ParamName);
  }
}