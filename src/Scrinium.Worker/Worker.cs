using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Worker;

/// <summary>
/// Reads the outbox. Consumers and repositories are scoped, so they are resolved from a new scope for
/// every batch instead of being injected into this singleton. When a batch was full it goes again at
/// once; otherwise it waits for the poll interval. Nothing is dispatched until the search schema is in
/// place, so no document is indexed with guessed field types.
/// </summary>
public sealed partial class Worker : BackgroundService
{
  private readonly ILogger<Worker> _logger;
  private readonly IServiceScopeFactory _scopeFactory;
  private readonly OutboxOptions _options;
  private readonly TimeProvider _timeProvider;

  public Worker(
    ILogger<Worker> logger,
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(logger);
    ArgumentNullException.ThrowIfNull(scopeFactory);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(timeProvider);

    _logger = logger;
    _scopeFactory = scopeFactory;
    _options = options.Value;
    _timeProvider = timeProvider;
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    bool schemaReady = false;

    while (!stoppingToken.IsCancellationRequested)
    {
      bool moreWaiting = false;
      try
      {
        using (IServiceScope scope = _scopeFactory.CreateScope())
        {
          if (!schemaReady)
          {
            ISearchSchemaInitializer schema = scope.ServiceProvider.GetRequiredService<ISearchSchemaInitializer>();
            await schema.EnsureSchemaAsync(stoppingToken);
            schemaReady = true;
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

      if (moreWaiting)
      {
        continue;
      }

      try
      {
        await Task.Delay(_options.PollInterval, _timeProvider, stoppingToken);
      }
      catch (OperationCanceledException)
      {
        break;
      }
    }
  }

  [LoggerMessage(Level = LogLevel.Error, Message = "Error occurred while processing outbox messages.")]
  private static partial void LogBatchFailed(ILogger logger, Exception exception);
}