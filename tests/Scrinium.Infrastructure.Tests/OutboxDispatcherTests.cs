using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Infrastructure.Tests;

public class OutboxDispatcherTests
{
  private const int BatchSize = 3;
  private static readonly OutboxWorkerId WorkerId = new("host-a");
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

  private readonly Mock<IOutboxRepository> _repository = new();
  private readonly Mock<IOutboxConsumer> _consumer = new();

  public OutboxDispatcherTests()
  {
    _consumer.Setup(c => c.Name).Returns("indexer");
    _repository
      .Setup(r => r.ClaimAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Array.Empty<OutboxMessage>());
  }

  [Fact]
  public async Task DispatchBatchAsync_TwoConsumers_ClaimsForEachWithOptionsAndWorkerId()
  {
    Mock<IOutboxConsumer> audit = new();
    audit.Setup(c => c.Name).Returns("audit");

    await CreateDispatcher(_consumer.Object, audit.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    _repository.Verify(r => r.ClaimAsync("indexer", WorkerId.Value, BatchSize, OutboxDispatcher.MaxAttempts, Lease, It.IsAny<CancellationToken>()), Times.Once);
    _repository.Verify(r => r.ClaimAsync("audit", WorkerId.Value, BatchSize, OutboxDispatcher.MaxAttempts, Lease, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task DispatchBatchAsync_GateOfOneConsumerClosed_ClaimsOnlyForTheOther()
  {
    Mock<IOutboxConsumer> audit = new();
    audit.Setup(c => c.Name).Returns("audit");
    Mock<IOutboxConsumerGate> closed = new();
    closed.Setup(g => g.Consumer).Returns("indexer");
    closed.Setup(g => g.IsOpenAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
    Mock<IOutboxConsumerGate> open = new();
    open.Setup(g => g.Consumer).Returns("audit");
    open.Setup(g => g.IsOpenAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

    await CreateDispatcher([closed.Object, open.Object], _consumer.Object, audit.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    _repository.Verify(r => r.ClaimAsync("indexer", It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
    _repository.Verify(r => r.ClaimAsync("audit", WorkerId.Value, BatchSize, OutboxDispatcher.MaxAttempts, Lease, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task DispatchBatchAsync_NothingClaimed_DoesNotCallConsumerAndReturnsFalse()
  {
    bool full = await CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    Assert.False(full);
    _consumer.Verify(c => c.HandleBatchAsync(It.IsAny<IReadOnlyList<OutboxMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task DispatchBatchAsync_MixedOutcomes_CompletesSuccessesAndFailsFailures()
  {
    OutboxMessage good = NewMessage();
    OutboxMessage bad = NewMessage();
    SetupClaim(good, bad);
    SetupOutcomes(DeliveryOutcome.Success(good.Id), DeliveryOutcome.Failure(bad.Id, "broken"));
    SetupFail(1);

    await CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    _repository.Verify(r => r.CompleteAsync(
      "indexer", WorkerId.Value, It.Is<IReadOnlyCollection<Identity>>(ids => ids.SequenceEqual(new[] { good.Id })), It.IsAny<CancellationToken>()), Times.Once);
    _repository.Verify(r => r.FailAsync("indexer", WorkerId.Value, bad.Id, "broken", It.IsAny<CancellationToken>()), Times.Once);
    _repository.Verify(r => r.FailAsync(It.IsAny<string>(), It.IsAny<string>(), good.Id, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task DispatchBatchAsync_ConsumerThrows_FailsEveryMessageInTheBatch()
  {
    OutboxMessage first = NewMessage();
    OutboxMessage second = NewMessage();
    SetupClaim(first, second);
    _consumer
      .Setup(c => c.HandleBatchAsync(It.IsAny<IReadOnlyList<OutboxMessage>>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("Search index down"));
    SetupFail(1);

    await CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    _repository.Verify(r => r.FailAsync("indexer", WorkerId.Value, first.Id, "Search index down", It.IsAny<CancellationToken>()), Times.Once);
    _repository.Verify(r => r.FailAsync("indexer", WorkerId.Value, second.Id, "Search index down", It.IsAny<CancellationToken>()), Times.Once);
    _repository.Verify(r => r.CompleteAsync(
      It.IsAny<string>(), It.IsAny<string>(), It.Is<IReadOnlyCollection<Identity>>(ids => ids.Count > 0), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task DispatchBatchAsync_ConsumerOmitsAnOutcome_FailsThatMessage()
  {
    OutboxMessage answered = NewMessage();
    OutboxMessage forgotten = NewMessage();
    SetupClaim(answered, forgotten);
    SetupOutcomes(DeliveryOutcome.Success(answered.Id));
    SetupFail(1);

    await CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    _repository.Verify(r => r.FailAsync("indexer", WorkerId.Value, forgotten.Id, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task DispatchBatchAsync_LastAttemptFails_RecordsFailureWithoutThrowing()
  {
    OutboxMessage message = NewMessage();
    SetupClaim(message);
    SetupOutcomes(DeliveryOutcome.Failure(message.Id, "still broken"));
    SetupFail(OutboxDispatcher.MaxAttempts);

    bool full = await CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    Assert.False(full);
    _repository.Verify(r => r.FailAsync("indexer", WorkerId.Value, message.Id, "still broken", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task DispatchBatchAsync_LeaseLostBeforeFailureWasRecorded_DoesNotThrow()
  {
    OutboxMessage message = NewMessage();
    SetupClaim(message);
    SetupOutcomes(DeliveryOutcome.Failure(message.Id, "late"));
    SetupFail(null);

    await CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    _repository.Verify(r => r.FailAsync("indexer", WorkerId.Value, message.Id, "late", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Theory]
  [InlineData(BatchSize, true)]
  [InlineData(BatchSize - 1, false)]
  public async Task DispatchBatchAsync_ClaimSize_ReportsWhetherTheBatchWasFull(int claimed, bool expectedFull)
  {
    OutboxMessage[] messages = Enumerable.Range(0, claimed).Select(_ => NewMessage()).ToArray();
    SetupClaim(messages);
    SetupOutcomes(messages.Select(m => DeliveryOutcome.Success(m.Id)).ToArray());

    bool full = await CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    Assert.Equal(expectedFull, full);
  }

  [Fact]
  public async Task DispatchBatchAsync_PostponedMessages_AreReleasedWithoutAFailureAndMoreIsWaiting()
  {
    OutboxMessage done = NewMessage();
    OutboxMessage waits = NewMessage();
    SetupClaim(done, waits);
    SetupOutcomes(DeliveryOutcome.Success(done.Id), DeliveryOutcome.Postponed(waits.Id));

    bool more = await CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken);

    Assert.True(more);
    _repository.Verify(r => r.ReleaseAsync(
      "indexer", WorkerId.Value, It.Is<IReadOnlyCollection<Identity>>(ids => ids.SequenceEqual(new[] { waits.Id })), It.IsAny<CancellationToken>()), Times.Once);
    _repository.Verify(r => r.FailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task DispatchBatchAsync_FullBatchPostponedByAnOutage_ReportsNoMoreWaitingAndClaimsNothingUntilThePauseEnds()
  {
    FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero));
    SearchOutagePause pause = new(time);
    OutboxMessage[] messages = [.. Enumerable.Range(0, BatchSize).Select(_ => NewMessage())];
    _consumer.Setup(c => c.Name).Returns(pause.Consumer);
    _repository
      .Setup(r => r.ClaimAsync(pause.Consumer, It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(messages);
    _consumer
      .Setup(c => c.HandleBatchAsync(It.IsAny<IReadOnlyList<OutboxMessage>>(), It.IsAny<CancellationToken>()))
      .Callback(() => pause.Start())
      .ReturnsAsync([.. messages.Select(m => DeliveryOutcome.Postponed(m.Id))]);
    OutboxDispatcher dispatcher = CreateDispatcher([pause], _consumer.Object);

    Assert.False(await dispatcher.DispatchBatchAsync(TestContext.Current.CancellationToken));
    await dispatcher.DispatchBatchAsync(TestContext.Current.CancellationToken);
    VerifyClaims(Times.Once());

    time.Advance(SearchOutagePause.FirstPause);
    await dispatcher.DispatchBatchAsync(TestContext.Current.CancellationToken);
    VerifyClaims(Times.Exactly(2));

    void VerifyClaims(Times times) =>
      _repository.Verify(r => r.ClaimAsync(pause.Consumer, It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), times);
  }

  [Fact]
  public async Task DispatchBatchAsync_ConsumerCancelled_PropagatesWithoutRecordingFailure()
  {
    SetupClaim(NewMessage());
    _consumer
      .Setup(c => c.HandleBatchAsync(It.IsAny<IReadOnlyList<OutboxMessage>>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new OperationCanceledException());

    await Assert.ThrowsAsync<OperationCanceledException>(
      () => CreateDispatcher(_consumer.Object).DispatchBatchAsync(TestContext.Current.CancellationToken));

    _repository.Verify(r => r.FailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void Constructor_NullRepository_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => new OutboxDispatcher(
      null!, [], [], Options.Create(new OutboxOptions()), WorkerId, NullLogger<OutboxDispatcher>.Instance));
  }

  private static OutboxMessage NewMessage() => new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, "{}", new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc), TestActors.System, new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc));

  private void SetupClaim(params OutboxMessage[] messages)
  {
    _repository
      .Setup(r => r.ClaimAsync("indexer", It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(messages);
  }

  private void SetupOutcomes(params DeliveryOutcome[] outcomes)
  {
    _consumer
      .Setup(c => c.HandleBatchAsync(It.IsAny<IReadOnlyList<OutboxMessage>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(outcomes);
  }

  private void SetupFail(int? attemptsAfter)
  {
    _repository
      .Setup(r => r.FailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(attemptsAfter);
  }

  private OutboxDispatcher CreateDispatcher(params IOutboxConsumer[] consumers) => CreateDispatcher([], consumers);

  private OutboxDispatcher CreateDispatcher(IOutboxConsumerGate[] gates, params IOutboxConsumer[] consumers) =>
    new(
      _repository.Object,
      consumers,
      gates,
      Options.Create(new OutboxOptions { BatchSize = BatchSize, LeaseDuration = Lease }),
      WorkerId,
      NullLogger<OutboxDispatcher>.Instance);
}