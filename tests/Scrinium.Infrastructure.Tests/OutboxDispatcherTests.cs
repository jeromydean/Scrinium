using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Infrastructure.Tests;

public class OutboxDispatcherTests
{
  private static readonly string[] KnownTypes = ["Known"];

  private readonly Mock<IOutboxRepository> _repository = new();
  private readonly Mock<IOutboxMessageHandler> _handler = new();

  public OutboxDispatcherTests()
  {
    _handler.Setup(h => h.MessageType).Returns("Known");
  }

  [Fact]
  public async Task DispatchBatchAsync_Always_RequestsOnlyHandledTypesBelowMaxAttempts()
  {
    SetupMessages();

    await CreateDispatcher().DispatchBatchAsync(10, CancellationToken.None);

    _repository.Verify(r => r.GetUnprocessedAsync(
      10,
      It.Is<IReadOnlyCollection<string>>(t => t.SequenceEqual(KnownTypes)),
      OutboxDispatcher.MaxAttempts,
      It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task DispatchBatchAsync_HandlerSucceeds_MarksMessageProcessed()
  {
    OutboxMessage message = new(Identity.New(), "Known", "{}");
    SetupMessages(message);

    int processed = await CreateDispatcher().DispatchBatchAsync(10, CancellationToken.None);

    Assert.Equal(1, processed);
    _repository.Verify(r => r.MarkAsProcessedAsync(message.Id, It.IsAny<CancellationToken>()), Times.Once);
    _repository.Verify(r => r.RecordFailureAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task DispatchBatchAsync_HandlerFails_RecordsFailureAndContinuesWithNextMessage()
  {
    OutboxMessage failing = new(Identity.New(), "Known", "bad");
    OutboxMessage succeeding = new(Identity.New(), "Known", "good");
    SetupMessages(failing, succeeding);
    _handler.Setup(h => h.HandleAsync("bad", It.IsAny<CancellationToken>())).ThrowsAsync(new FormatException("broken"));

    int processed = await CreateDispatcher().DispatchBatchAsync(10, CancellationToken.None);

    Assert.Equal(1, processed);
    _repository.Verify(r => r.RecordFailureAsync(failing.Id, "broken", It.IsAny<CancellationToken>()), Times.Once);
    _repository.Verify(r => r.MarkAsProcessedAsync(failing.Id, It.IsAny<CancellationToken>()), Times.Never);
    _repository.Verify(r => r.MarkAsProcessedAsync(succeeding.Id, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task DispatchBatchAsync_HandlerCancelled_PropagatesWithoutRecordingFailure()
  {
    OutboxMessage message = new(Identity.New(), "Known", "{}");
    SetupMessages(message);
    _handler.Setup(h => h.HandleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

    await Assert.ThrowsAsync<OperationCanceledException>(() => CreateDispatcher().DispatchBatchAsync(10, CancellationToken.None));

    _repository.Verify(r => r.RecordFailureAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void Constructor_NullRepository_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => new OutboxDispatcher(null!, [], NullLogger<OutboxDispatcher>.Instance));
  }

  private void SetupMessages(params OutboxMessage[] messages)
  {
    _repository
      .Setup(r => r.GetUnprocessedAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(messages);
  }

  private OutboxDispatcher CreateDispatcher() =>
    new(_repository.Object, [_handler.Object], NullLogger<OutboxDispatcher>.Instance);
}