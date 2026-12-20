using Microsoft.Extensions.Time.Testing;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Infrastructure.Tests;

public sealed class OutboxSignalLatchTests
{
  private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
  private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
  private readonly OutboxSignalLatch _latch;

  public OutboxSignalLatchTests()
  {
    _latch = new OutboxSignalLatch(_time);
  }

  [Fact]
  public async Task WaitAsync_SetBeforeWait_ReturnsTrueAtOnce()
  {
    _latch.Set();

    bool signalled = await _latch.WaitAsync(Timeout, TestContext.Current.CancellationToken);

    Assert.True(signalled);
  }

  [Fact]
  public async Task WaitAsync_SetDuringWait_ReturnsTrueBeforeTheTimeout()
  {
    Task<bool> wait = _latch.WaitAsync(Timeout, TestContext.Current.CancellationToken);
    Assert.False(wait.IsCompleted);

    _latch.Set();

    Assert.True(await wait.WaitAsync(TestTimeout, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task WaitAsync_NoSignal_ReturnsFalseWhenTheTimeoutPasses()
  {
    Task<bool> wait = _latch.WaitAsync(Timeout, TestContext.Current.CancellationToken);

    _time.Advance(Timeout);

    Assert.False(await wait.WaitAsync(TestTimeout, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task WaitAsync_SeveralSetsBeforeOneWait_CountAsOne()
  {
    _latch.Set();
    _latch.Set();
    await _latch.WaitAsync(Timeout, TestContext.Current.CancellationToken);

    Task<bool> second = _latch.WaitAsync(Timeout, TestContext.Current.CancellationToken);
    _time.Advance(Timeout);

    Assert.False(await second.WaitAsync(TestTimeout, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task WaitAsync_Cancelled_ThrowsOperationCanceledException()
  {
    using (CancellationTokenSource cts = new())
    {
      Task<bool> wait = _latch.WaitAsync(Timeout, cts.Token);

      await cts.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(TestTimeout, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task WaitAsync_NegativeTimeout_ThrowsArgumentOutOfRangeException()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
      () => _latch.WaitAsync(TimeSpan.FromSeconds(-1), TestContext.Current.CancellationToken));
  }
}