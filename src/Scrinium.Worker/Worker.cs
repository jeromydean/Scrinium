using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Worker;

/// <summary>
/// Reads the outbox. Consumers and repositories are scoped, so they are resolved from a new scope for
/// every batch instead of being injected into this singleton. When a batch was full it goes again at
/// once; otherwise it waits for an <see cref="IOutboxSignal"/> or the poll interval, whichever comes
/// first. Retention runs at most once per <see cref="RetentionInterval"/>. The search indexer is held back
/// (<see cref="Handlers.SearchIndexerGate"/>) until the live index's mapping was checked, so no document is
/// indexed with guessed field types. While the mapping is out of date (ADMIN-1) the Worker keeps running: it
/// checks the mapping again every loop, reports it through <see cref="SearchMappingState"/>, and the indexer
/// writes only to a rebuild's target until the rebuild swaps the alias.
/// </summary>
public sealed partial class Worker : BackgroundService
{
  /// <summary>The least time between two retention runs.</summary>
  public static readonly TimeSpan RetentionInterval = TimeSpan.FromHours(1);

  private readonly ILogger<Worker> _logger;
  private readonly IServiceScopeFactory _scopeFactory;
  private readonly IOutboxSignal _signal;
  private readonly OutboxOptions _options;
  private readonly TimeProvider _timeProvider;
  private readonly SearchMappingState _mapping;
  private DateTimeOffset? _lastRetention;

  public Worker(
    ILogger<Worker> logger,
    IServiceScopeFactory scopeFactory,
    IOutboxSignal signal,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    SearchMappingState mapping)
  {
    ArgumentNullException.ThrowIfNull(logger);
    ArgumentNullException.ThrowIfNull(scopeFactory);
    ArgumentNullException.ThrowIfNull(signal);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(mapping);

    _logger = logger;
    _scopeFactory = scopeFactory;
    _signal = signal;
    _options = options.Value;
    _timeProvider = timeProvider;
    _mapping = mapping;
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    while (!stoppingToken.IsCancellationRequested)
    {
      bool moreWaiting = false;
      try
      {
        using (IServiceScope scope = _scopeFactory.CreateScope())
        {
          if (_mapping.Status != SearchMappingStatus.UpToDate)
          {
            await CheckMappingAsync(scope.ServiceProvider.GetRequiredService<ISearchSchemaInitializer>(), stoppingToken);
          }

          OutboxDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<OutboxDispatcher>();
          moreWaiting = await dispatcher.DispatchBatchAsync(stoppingToken);
        }
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        break;
      }
      catch (Exception ex)
      {
        LogBatchFailed(_logger, ex);
      }

      await RunRetentionIfDueAsync(stoppingToken);

      if (moreWaiting)
      {
        continue;
      }

      try
      {
        await _signal.WaitAsync(_options.PollInterval, stoppingToken);
      }
      catch (OperationCanceledException)
      {
        break;
      }
    }
  }

  // An out-of-date mapping no longer stops the Worker: the indexer waits for a rebuild instead.
  private async Task CheckMappingAsync(ISearchSchemaInitializer schema, CancellationToken stoppingToken)
  {
    try
    {
      await schema.EnsureSchemaAsync(stoppingToken);
      if (_mapping.Status == SearchMappingStatus.OutOfDate)
      {
        LogMappingFixed(_logger);
      }

      _mapping.SetUpToDate();
    }
    catch (SearchMappingOutOfDateException ex)
    {
      if (_mapping.SetOutOfDate(ex.Message))
      {
        LogMappingOutOfDate(_logger, ex.Message);
      }
    }
  }

  private async Task RunRetentionIfDueAsync(CancellationToken stoppingToken)
  {
    DateTimeOffset now = _timeProvider.GetUtcNow();
    if (_lastRetention is DateTimeOffset last && now - last < RetentionInterval)
    {
      return;
    }

    // Counted as run even when it fails, so a broken database isn't hit again on every loop.
    _lastRetention = now;
    try
    {
      using (IServiceScope scope = _scopeFactory.CreateScope())
      {
        IOutboxRetention retention = scope.ServiceProvider.GetRequiredService<IOutboxRetention>();
        OutboxRetentionResult result = await retention.RunAsync(stoppingToken);
        if (result.DeletedEvents > 0)
        {
          LogRetentionDeleted(_logger, result.DeletedEvents);
        }

        if (result.DeadLetters > 0)
        {
          LogDeadLetters(_logger, result.DeadLetters);
        }
      }
    }
    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
    {
      // Shutting down; the loop ends next.
    }
    catch (Exception ex)
    {
      LogRetentionFailed(_logger, ex);
    }
  }

  [LoggerMessage(Level = LogLevel.Error, Message = "The search index mapping is out of date; index changes wait until an admin rebuilds the index: {Problem}")]
  private static partial void LogMappingOutOfDate(ILogger logger, string problem);

  [LoggerMessage(Level = LogLevel.Information, Message = "The search index mapping is up to date again; index changes resume")]
  private static partial void LogMappingFixed(ILogger logger);

  [LoggerMessage(Level = LogLevel.Error, Message = "Error occurred while processing outbox messages.")]
  private static partial void LogBatchFailed(ILogger logger, Exception exception);

  [LoggerMessage(Level = LogLevel.Information, Message = "Outbox retention deleted {Count} processed events")]
  private static partial void LogRetentionDeleted(ILogger logger, int count);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The outbox holds {Count} dead deliveries that won't be retried; see the outbox_dead_letters view")]
  private static partial void LogDeadLetters(ILogger logger, int count);

  [LoggerMessage(Level = LogLevel.Error, Message = "Outbox retention failed; it runs again in an hour")]
  private static partial void LogRetentionFailed(ILogger logger, Exception exception);
}