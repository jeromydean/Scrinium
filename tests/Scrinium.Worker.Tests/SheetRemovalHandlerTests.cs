using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

public class SheetRemovalHandlerTests
{
  private readonly Mock<ISearchService> _search = new();
  private readonly SheetRemovalHandler _handler;

  public SheetRemovalHandlerTests()
  {
    _handler = new SheetRemovalHandler(_search.Object, NullLogger<SheetRemovalHandler>.Instance);
  }

  [Fact]
  public void MessageType_Always_MatchesProducerConstant()
  {
    Assert.Equal(OutboxMessageTypes.SheetRemoved, _handler.MessageType);
  }

  [Fact]
  public async Task HandleAsync_ValidPayload_RemovesSheet()
  {
    Identity id = Identity.New();

    await _handler.HandleAsync(OutboxPayload.ForEntity(id), CancellationToken.None);

    _search.Verify(s => s.RemoveSheetAsync(id, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleAsync_InvalidPayload_ThrowsFormatException()
  {
    await Assert.ThrowsAsync<FormatException>(() => _handler.HandleAsync("{}", CancellationToken.None));
  }
}