using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Search;
using Scrinium.Worker.Handlers;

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
  private readonly Mock<IOutboxRetention> _retention = new();
  private readonly Mock<ISearchIndexRebuildRepository> _rebuilds = new();
  private readonly SearchMappingState _mapping = new();
  private readonly RecordingLogger<Worker> _logger = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
  private readonly OutboxSignalLatch _signal;

  public WorkerTests()
  {
    _signal = new OutboxSignalLatch(_time);
    _retention
      .Setup(r => r.RunAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new OutboxRetentionResult(0, 0));
    _consumer.Setup(c => c.Name).Returns(OutboxSubscriptions.SearchIndexer);
    _consumer
      .Setup(c => c.HandleBatchAsync(It.IsAny<IReadOnlyList<OutboxMessage>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyList<OutboxMessage> messages, CancellationToken _) => messages.Select(m => DeliveryOutcome.Success(m.Id)).ToList());
  }

  [Fact]
  public async Task ExecuteAsync_SchemaReady_DispatchesOutboxBatch()
  {
    CallCounter claims = SetupClaims();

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
  public async Task ExecuteAsync_SchemaReady_MarksTheMappingUpToDate()
  {
    CallCounter claims = SetupClaims();

    await RunUntilAsync(() => claims.WaitForAsync(1));

    Assert.Equal(SearchMappingStatus.UpToDate, _mapping.Status);
  }

  [Fact]
  public async Task ExecuteAsync_MappingOutOfDate_KeepsRunningChecksAgainAndDispatchesNothingToTheIndexer()
  {
    CallCounter checks = CountSchemaChecks(_ => throw new SearchMappingOutOfDateException("Field 'bundle_id' changed."));

    await RunUntilAsync(async () =>
    {
      await checks.WaitForAsync(1);
      _signal.Set();
      await checks.WaitForAsync(2);
    });

    Assert.Equal(SearchMappingStatus.OutOfDate, _mapping.Status);
    Assert.Equal("Field 'bundle_id' changed.", _mapping.Problem);
    _outbox.Verify(
      r => r.ClaimAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()),
      Times.Never);
    Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("rebuilds the index", StringComparison.Ordinal));
  }

  [Fact]
  public async Task ExecuteAsync_MappingOutOfDateWhileARebuildBuilds_DispatchesToTheIndexer()
  {
    CountSchemaChecks(_ => throw new SearchMappingOutOfDateException("Field 'bundle_id' changed."));
    _rebuilds.Setup(r => r.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(TestRebuilds.InState(SearchIndexRebuildState.Building));
    CallCounter claims = SetupClaims();

    await RunUntilAsync(() => claims.WaitForAsync(1));

    Assert.Equal(SearchMappingStatus.OutOfDate, _mapping.Status);
  }

  [Fact]
  public async Task ExecuteAsync_MappingFixedByARebuild_ResumesDispatching()
  {
    CallCounter checks = CountSchemaChecks(call => call == 1 ? throw new SearchMappingOutOfDateException("Field 'bundle_id' changed.") : Task.CompletedTask);
    CallCounter claims = SetupClaims();

    await RunUntilAsync(async () =>
    {
      await checks.WaitForAsync(1);
      _signal.Set();
      await claims.WaitForAsync(1);
    });

    Assert.Equal(SearchMappingStatus.UpToDate, _mapping.Status);
    Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("resume", StringComparison.Ordinal));
  }

  [Fact]
  public async Task ExecuteAsync_FullBatch_ClaimsAgainWithoutWaiting()
  {
    CallCounter claims = SetupClaims(NewMessages(BatchSize));

    // The fake clock never moves, so a second claim proves the Worker didn't wait for the poll interval.
    await RunUntilAsync(() => claims.WaitForAsync(2));

    Assert.True(claims.Count >= 2);
  }

  [Fact]
  public async Task ExecuteAsync_PartialBatch_WaitsForThePollIntervalBeforeClaimingAgain()
  {
    CallCounter claims = SetupClaims(NewMessages(BatchSize - 1));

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

  [Fact]
  public async Task ExecuteAsync_SignalDuringWait_ClaimsAgainBeforeThePollInterval()
  {
    CallCounter claims = SetupClaims(NewMessages(BatchSize - 1));

    await RunUntilAsync(async () =>
    {
      await claims.WaitForAsync(1);

      // The fake clock never moves, so a second claim proves the signal ended the wait.
      _signal.Set();
      await claims.WaitForAsync(2);
    });

    Assert.True(claims.Count >= 2);
  }

  [Fact]
  public async Task ExecuteAsync_ManyLoopsWithinAnHour_RunsRetentionOnce()
  {
    CallCounter claims = SetupClaims();
    CallCounter retentionRuns = CountRetentionRuns(new OutboxRetentionResult(0, 0));

    await RunUntilAsync(async () =>
    {
      await retentionRuns.WaitForAsync(1);
      for (int loop = 2; loop <= 4; loop++)
      {
        _signal.Set();
        await claims.WaitForAsync(loop);
      }

      Assert.Equal(1, retentionRuns.Count);

      // An hour later the next loop runs it again.
      _time.Advance(Worker.RetentionInterval);
      _signal.Set();
      await retentionRuns.WaitForAsync(2);
    });

    Assert.Equal(2, retentionRuns.Count);
  }

  [Fact]
  public async Task ExecuteAsync_RetentionFindsDeadLetters_LogsAWarningWithTheCount()
  {
    SetupClaims();
    CallCounter retentionRuns = CountRetentionRuns(new OutboxRetentionResult(0, 3));

    await RunUntilAsync(() => retentionRuns.WaitForAsync(1));

    Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("3 dead deliveries", StringComparison.Ordinal));
  }

  [Fact]
  public async Task ExecuteAsync_RetentionFindsNoDeadLetters_LogsNoWarning()
  {
    SetupClaims();
    CallCounter retentionRuns = CountRetentionRuns(new OutboxRetentionResult(2, 0));

    await RunUntilAsync(() => retentionRuns.WaitForAsync(1));

    Assert.DoesNotContain(_logger.Entries, e => e.Level >= LogLevel.Warning);
  }

  [Fact]
  public async Task ExecuteAsync_RetentionThrows_KeepsDispatching()
  {
    CallCounter claims = SetupClaims();
    _retention
      .Setup(r => r.RunAsync(It.IsAny<CancellationToken>()))
      .ThrowsAsync(new InvalidOperationException("Database down."));

    await RunUntilAsync(async () =>
    {
      await claims.WaitForAsync(1);
      _signal.Set();
      await claims.WaitForAsync(2);
    });

    Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error);
  }

  private CallCounter CountSchemaChecks(Func<int, Task> answer)
  {
    CallCounter counter = new();
    _schema
      .Setup(s => s.EnsureSchemaAsync(It.IsAny<CancellationToken>()))
      .Returns(() => answer(counter.Increment()));
    return counter;
  }

  private CallCounter CountRetentionRuns(OutboxRetentionResult result)
  {
    CallCounter counter = new();
    _retention
      .Setup(r => r.RunAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        counter.Increment();
        return result;
      });
    return counter;
  }

  private CallCounter SetupClaims(params OutboxMessage[][] batches)
  {
    CallCounter counter = new();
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
      .Select(_ => new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc), TestActors.System, new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc)))
      .ToArray();

  private async Task RunUntilAsync(Func<Task> condition)
  {
    using (ServiceProvider services = BuildServices())
    using (Worker worker = new(
      _logger,
      services.GetRequiredService<IServiceScopeFactory>(),
      _signal,
      Options.Create(new OutboxOptions { BatchSize = BatchSize, PollInterval = PollInterval }),
      _time,
      _mapping))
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
    services.AddSingleton(_retention.Object);
    services.AddSingleton(Options.Create(new OutboxOptions { BatchSize = BatchSize, PollInterval = PollInterval }));
    services.AddSingleton(new OutboxWorkerId("test-worker"));
    services.AddSingleton(_rebuilds.Object);
    services.AddSingleton(_mapping);
    services.AddScoped<IOutboxConsumerGate, SearchIndexerGate>();
    services.AddScoped<OutboxDispatcher>();
    return services.BuildServiceProvider();
  }

  /// <summary>Counts calls and lets a test wait until a given number has happened.</summary>
  private sealed class CallCounter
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