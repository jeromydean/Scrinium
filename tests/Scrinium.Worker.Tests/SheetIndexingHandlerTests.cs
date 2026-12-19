using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

public class SheetIndexingHandlerTests
{
  private readonly Mock<ISheetRepository> _sheets = new();
  private readonly Mock<ISearchService> _search = new();
  private readonly SheetIndexingHandler _handler;

  public SheetIndexingHandlerTests()
  {
    _handler = new SheetIndexingHandler(_sheets.Object, _search.Object, NullLogger<SheetIndexingHandler>.Instance);
  }

  [Fact]
  public void MessageType_Always_MatchesProducerConstant()
  {
    Assert.Equal(OutboxMessageTypes.SheetIndexed, _handler.MessageType);
  }

  [Fact]
  public async Task HandleAsync_ExistingSheet_IndexesIt()
  {
    Sheet sheet = Sheet.CreateRoot(Identity.New(), 1, Identity.New(), 0, new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), "alice");
    _sheets.Setup(r => r.GetByIdAsync(sheet.Id, It.IsAny<CancellationToken>())).ReturnsAsync(sheet);

    await _handler.HandleAsync(OutboxPayload.ForEntity(sheet.Id), CancellationToken.None);

    _search.Verify(s => s.IndexSheetAsync(sheet, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleAsync_MissingSheet_DoesNotIndex()
  {
    await _handler.HandleAsync(OutboxPayload.ForEntity(Identity.New()), CancellationToken.None);

    _search.Verify(s => s.IndexSheetAsync(It.IsAny<Sheet>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData("")]
  [InlineData("{}")]
  [InlineData("not json")]
  public async Task HandleAsync_InvalidPayload_ThrowsFormatException(string payload)
  {
    await Assert.ThrowsAsync<FormatException>(() => _handler.HandleAsync(payload, CancellationToken.None));
  }
}