using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Worker.Tests;

public class WorkerTests
{
  private const int BatchSize = 2;
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);
  private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

  // Long enough that a Worker looping without waiting would have claimed again many times over.
  private static readonly TimeSpan NoLoopWindow = TimeSpan.FromMilliseconds(300);

  private readonly Mock<ISearchSchemaInitializer> _schema = new();
  private readonly Mock<IOutboxRepository> _outbox = new();
  private readonly Mock<IOutboxConsumer> _consumer = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));

  public WorkerTests()
  {
    _consumer.Setup(c => c.Name).Returns("indexer");
    _consumer
      .Setup(c => c.HandleBatchAsync(It.IsAny<IReadOnlyList<OutboxMessage>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyList<OutboxMessage> messages, CancellationToken _) => messages.Select(m => DeliveryOutcome.Success(m.Id)).ToList());
  }

  [Fact]
  public async Task ExecuteAsync_SchemaReady_DispatchesOutboxBatch()
  {
    ClaimCounter claims = SetupClaims();

    await RunUntilAsync(() => claims.WaitForAsync(1));

    _schema.Verify(s => s.EnsureSchemaAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ExecuteAsync_SchemaFails_DoesNotDispatch()
  {
    TaskCompletionSource attempted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    _schema
      .Setup(s => s.EnsureSchemaAsync(It.IsAny<CancellationToken>()))
      .Callback(() => attempted.TrySetResult())
      .ThrowsAsync(new InvalidOperationException("Wrong field type."));

    await RunUntilAsync(() => attempted.Task.WaitAsync(WaitTimeout, TestContext.Current.CancellationToken));

    _outbox.Verify(
      r => r.ClaimAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()),
      Times.Never);
  }

  [Fact]
  public async Task ExecuteAsync_FullBatch_ClaimsAgainWithoutWaiting()
  {
    ClaimCounter claims = SetupClaims(NewMessages(BatchSize));

    // The fake clock never moves, so a second claim proves the Worker didn't wait for the poll interval.
    await RunUntilAsync(() => claims.WaitForAsync(2));

    Assert.True(claims.Count >= 2);
  }

  [Fact]
  public async Task ExecuteAsync_PartialBatch_WaitsForThePollIntervalBeforeClaimingAgain()
  {
    ClaimCounter claims = SetupClaims(NewMessages(BatchSize - 1));

    await RunUntilAsync(async () =>
    {
      await claims.WaitForAsync(1);
      await Task.Delay(NoLoopWindow, TestContext.Current.CancellationToken);
      Assert.Equal(1, claims.Count);

      // The Worker may not have started its delay yet when the clock first moves, so keep moving it.
      Task second = claims.WaitForAsync(2);
      while (!second.IsCompleted)
      {
        _time.Advance(PollInterval);
        await Task.WhenAny(second, Task.Delay(20, TestContext.Current.CancellationToken));
      }

      await second;
    });

    Assert.True(claims.Count >= 2);
  }

  private ClaimCounter SetupClaims(params OutboxMessage[][] batches)
  {
    ClaimCounter counter = new();
    _outbox
      .Setup(r => r.ClaimAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        int call = counter.Increment();
        return call <= batches.Length ? batches[call - 1] : Array.Empty<OutboxMessage>();
      });
    return counter;
  }

  private static OutboxMessage[] NewMessages(int count) =>
    Enumerable.Range(0, count)
      .Select(_ => new OutboxMessage(Identity.New(), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(Identity.New())))
      .ToArray();

  private async Task RunUntilAsync(Func<Task> condition)
  {
    using (ServiceProvider services = BuildServices())
    using (Worker worker = new(
      NullLogger<Worker>.Instance,
      services.GetRequiredService<IServiceScopeFactory>(),
      Options.Create(new OutboxOptions { BatchSize = BatchSize, PollInterval = PollInterval }),
      _time))
    {
      await worker.StartAsync(CancellationToken.None);
      try
      {
        await condition();
      }
      finally
      {
        await worker.StopAsync(CancellationToken.None);
      }
    }
  }

  private ServiceProvider BuildServices()
  {
    ServiceCollection services = new();
    services.AddSingleton<ILogger<OutboxDispatcher>>(NullLogger<OutboxDispatcher>.Instance);
    services.AddSingleton(_schema.Object);
    services.AddSingleton(_outbox.Object);
    services.AddSingleton(_consumer.Object);
    services.AddSingleton(Options.Create(new OutboxOptions { BatchSize = BatchSize, PollInterval = PollInterval }));
    services.AddSingleton(new OutboxWorkerId("test-worker"));
    services.AddScoped<OutboxDispatcher>();
    return services.BuildServiceProvider();
  }

  /// <summary>Counts claims and lets a test wait until a given number has happened.</summary>
  private sealed class ClaimCounter
  {
    private readonly Lock _gate = new();
    private readonly List<(int Target, TaskCompletionSource Done)> _waiters = new();
    private int _count;

    public int Count
    {
      get
      {
        lock (_gate)
        {
          return _count;
        }
      }
    }

    public int Increment()
    {
      lock (_gate)
      {
        _count++;
        foreach ((int target, TaskCompletionSource done) in _waiters.Where(w => w.Target <= _count))
        {
          done.TrySetResult();
        }

        return _count;
      }
    }

    public Task WaitForAsync(int target)
    {
      lock (_gate)
      {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_count >= target)
        {
          done.TrySetResult();
        }
        else
        {
          _waiters.Add((target, done));
        }

        return done.Task.WaitAsync(WaitTimeout, TestContext.Current.CancellationToken);
      }
    }
  }
}