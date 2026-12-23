using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Services.Processing;

namespace Scrinium.Processing;

/// <summary>
/// Runs <see cref="ProcessingOptions.Concurrency"/> slots. Each slot claims the requested renditions of one
/// source file (<see cref="RenditionRequestProcessor"/>) or else one ingestion job
/// (<see cref="IngestionPipeline"/>) at a time, in a new scope each, and looks again at once after a job;
/// when nothing is due it waits for a notification or <see cref="ProcessingOptions.PollInterval"/>.
/// Every slot has its own worker id, so the lease checks tell the slots apart.
/// </summary>
public sealed partial class ProcessingWorker : BackgroundService
{
  private readonly IServiceScopeFactory _scopeFactory;
  private readonly IOutboxSignal _signal;
  private readonly OutboxWorkerId _workerId;
  private readonly ProcessingOptions _options;
  private readonly CurrentWork _work;
  private readonly ILogger<ProcessingWorker> _logger;

  public ProcessingWorker(
    IServiceScopeFactory scopeFactory,
    IOutboxSignal signal,
    OutboxWorkerId workerId,
    IOptions<ProcessingOptions> options,
    CurrentWork work,
    ILogger<ProcessingWorker> logger)
  {
    ArgumentNullException.ThrowIfNull(scopeFactory);
    ArgumentNullException.ThrowIfNull(signal);
    ArgumentNullException.ThrowIfNull(workerId);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(work);
    ArgumentNullException.ThrowIfNull(logger);
    _scopeFactory = scopeFactory;
    _signal = signal;
    _workerId = workerId;
    _options = options.Value;
    _work = work;
    _logger = logger;
  }

  protected override Task ExecuteAsync(CancellationToken stoppingToken)
  {
    int slots = Math.Max(1, _options.Concurrency);
    LogStarted(_logger, _workerId.Value, slots);
    return Task.WhenAll(Enumerable.Range(1, slots).Select(slot => RunSlotAsync(string.Join('/', _workerId.Value, slot), stoppingToken)));
  }

  private async Task RunSlotAsync(string worker, CancellationToken stoppingToken)
  {
    while (!stoppingToken.IsCancellationRequested)
    {
      bool claimed = false;
      try
      {
        // Counted for the heartbeat while the slot claims and works (a claim that finds nothing takes milliseconds).
        using (_work.BeginJob())
        using (IServiceScope scope = _scopeFactory.CreateScope())
        {
          // Requested renditions first: someone is waiting for them, and they are quick (RENDER-1).
          RenditionRequestProcessor renditions = scope.ServiceProvider.GetRequiredService<RenditionRequestProcessor>();
          claimed = await renditions.ProcessNextAsync(worker, stoppingToken);
          if (!claimed)
          {
            IngestionPipeline pipeline = scope.ServiceProvider.GetRequiredService<IngestionPipeline>();
            claimed = await pipeline.ProcessNextAsync(worker, stoppingToken);
          }
        }
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        break;
      }
      catch (Exception ex)
      {
        // The job, if one was claimed, is retried when its lease runs out.
        LogSlotFailed(_logger, ex, worker);
      }

      if (claimed)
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

  [LoggerMessage(Level = LogLevel.Information, Message = "Processing worker {WorkerId} started with {Slots} slot(s)")]
  private static partial void LogStarted(ILogger logger, string workerId, int slots);

  [LoggerMessage(Level = LogLevel.Error, Message = "Processing slot {Worker} failed; it carries on with the next job")]
  private static partial void LogSlotFailed(ILogger logger, Exception exception, string worker);
}