using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class OutboxDeliveryTests
{
  private static readonly DateTime CreatedAt = new(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

  [Fact]
  public void TruncateError_LongError_TruncatesToMaxLength()
  {
    string error = OutboxDelivery.TruncateError(new string('x', OutboxDelivery.MaxErrorLength + 10));

    Assert.Equal(OutboxDelivery.MaxErrorLength, error.Length);
  }

  [Fact]
  public void TruncateError_ErrorAtMaxLength_IsKeptWhole()
  {
    string original = new('x', OutboxDelivery.MaxErrorLength);

    Assert.Equal(original, OutboxDelivery.TruncateError(original));
  }

  [Fact]
  public void TruncateError_NullError_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => OutboxDelivery.TruncateError(null!));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void Constructor_BlankConsumer_ThrowsArgumentException(string consumer)
  {
    Assert.Throws<ArgumentException>(() => new OutboxDelivery(Identity.FromGuid(Guid.NewGuid()), consumer, CreatedAt));
  }

  [Fact]
  public void Constructor_ConsumerTooLong_ThrowsArgumentException()
  {
    string consumer = new('c', OutboxDelivery.MaxConsumerLength + 1);

    Assert.Throws<ArgumentException>(() => new OutboxDelivery(Identity.FromGuid(Guid.NewGuid()), consumer, CreatedAt));
  }
}