using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

public class BundleIndexingHandlerTests
{
  private readonly Mock<IBundleRepository> _bundles = new();
  private readonly Mock<ISearchService> _search = new();
  private readonly BundleIndexingHandler _handler;

  public BundleIndexingHandlerTests()
  {
    _handler = new BundleIndexingHandler(_bundles.Object, _search.Object, NullLogger<BundleIndexingHandler>.Instance);
  }

  [Fact]
  public void MessageType_Always_MatchesProducerConstant()
  {
    Assert.Equal(OutboxMessageTypes.BundleIndexed, _handler.MessageType);
  }

  [Fact]
  public async Task HandleAsync_ExistingBundle_IndexesIt()
  {
    Bundle bundle = new(Identity.New(), "Bundle");
    _bundles.Setup(r => r.GetByIdAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync(bundle);

    await _handler.HandleAsync(OutboxPayload.ForEntity(bundle.Id), CancellationToken.None);

    _search.Verify(s => s.IndexBundleAsync(bundle, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleAsync_MissingBundle_DoesNotIndex()
  {
    await _handler.HandleAsync(OutboxPayload.ForEntity(Identity.New()), CancellationToken.None);

    _search.Verify(s => s.IndexBundleAsync(It.IsAny<Bundle>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task HandleAsync_InvalidPayload_ThrowsFormatException()
  {
    await Assert.ThrowsAsync<FormatException>(() => _handler.HandleAsync("{}", CancellationToken.None));
  }
}