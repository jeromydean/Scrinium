using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class OutboxPayloadTests
{
  [Fact]
  public void For_Record_SerializesItWithCamelCaseNames()
  {
    Assert.Equal("""{"index":"scrinium-1","newReplicas":2}""", OutboxPayload.For(new { Index = "scrinium-1", NewReplicas = 2 }));
  }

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

  [Fact]
  public void ForSheet_RoundTrip_ReturnsSheetAndBundle()
  {
    Identity sheetId = Identity.FromGuid(Guid.NewGuid());
    Identity bundleId = Identity.FromGuid(Guid.NewGuid());

    string payload = OutboxPayload.ForSheet(sheetId, bundleId);

    Assert.True(OutboxPayload.TryReadSheet(payload, out SheetDocumentKey? key));
    Assert.Equal(new SheetDocumentKey(bundleId, sheetId), key);
  }

  [Fact]
  public void ForSheet_Always_UsesCamelCaseProperties()
  {
    Identity sheetId = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));
    Identity bundleId = new(Guid.Parse("66666666-7777-8888-9999-000000000000"));

    Assert.Equal(
      """{"id":"11111111-2222-3333-4444-555555555555","bundleId":"66666666-7777-8888-9999-000000000000"}""",
      OutboxPayload.ForSheet(sheetId, bundleId));
  }

  [Fact]
  public void ForSheet_NullBundleId_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => OutboxPayload.ForSheet(Identity.FromGuid(Guid.NewGuid()), null!));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("not json")]
  [InlineData("{}")]
  [InlineData("{\"id\":\"11111111-2222-3333-4444-555555555555\"}")]
  [InlineData("{\"id\":\"11111111-2222-3333-4444-555555555555\",\"bundleId\":\"00000000-0000-0000-0000-000000000000\"}")]
  [InlineData("{\"id\":\"00000000-0000-0000-0000-000000000000\",\"bundleId\":\"11111111-2222-3333-4444-555555555555\"}")]
  public void TryReadSheet_InvalidPayload_ReturnsFalse(string? payload)
  {
    Assert.False(OutboxPayload.TryReadSheet(payload, out SheetDocumentKey? key));
    Assert.Null(key);
  }
}