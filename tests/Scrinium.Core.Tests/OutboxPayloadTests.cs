using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class OutboxPayloadTests
{
  [Fact]
  public void ForEntity_RoundTrip_ReturnsSameId()
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());

    string payload = OutboxPayload.ForEntity(id);

    Assert.True(OutboxPayload.TryReadEntityId(payload, out Identity? parsed));
    Assert.Equal(id, parsed);
  }

  [Fact]
  public void ForEntity_Always_UsesCamelCaseIdProperty()
  {
    Identity id = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));

    Assert.Equal("{\"id\":\"11111111-2222-3333-4444-555555555555\"}", OutboxPayload.ForEntity(id));
  }

  [Fact]
  public void ForEntity_NullId_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => OutboxPayload.ForEntity(null!));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("not json")]
  [InlineData("{}")]
  [InlineData("{\"id\":\"not-a-guid\"}")]
  [InlineData("{\"id\":\"00000000-0000-0000-0000-000000000000\"}")]
  public void TryReadEntityId_InvalidPayload_ReturnsFalse(string? payload)
  {
    Assert.False(OutboxPayload.TryReadEntityId(payload, out Identity? id));
    Assert.Null(id);
  }
}