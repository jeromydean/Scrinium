using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class OutboxMessageTests
{
  [Fact]
  public void RecordFailure_CalledTwice_IncrementsAttemptsAndKeepsLatestError()
  {
    OutboxMessage message = new(Identity.New(), "Type", "{}");

    message.RecordFailure("first");
    message.RecordFailure("second");

    Assert.Equal(2, message.Attempts);
    Assert.Equal("second", message.LastError);
  }

  [Fact]
  public void RecordFailure_LongError_TruncatesToMaxLength()
  {
    OutboxMessage message = new(Identity.New(), "Type", "{}");

    message.RecordFailure(new string('x', OutboxMessage.MaxErrorLength + 10));

    Assert.Equal(OutboxMessage.MaxErrorLength, message.LastError?.Length);
  }

  [Fact]
  public void RecordFailure_NullError_ThrowsArgumentNullException()
  {
    OutboxMessage message = new(Identity.New(), "Type", "{}");

    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => message.RecordFailure(null!));
  }
}