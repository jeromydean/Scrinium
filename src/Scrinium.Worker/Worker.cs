using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Worker;

/// <summary>
/// Polls the outbox. Handlers and repositories are scoped, so they are resolved from a new
/// scope for every batch instead of being injected into this singleton. Nothing is dispatched
/// until the search schema is in place, so no document is indexed with guessed field types.
/// </summary>
public sealed partial class Worker(
  ILogger<Worker> logger,
  IServiceScopeFactory scopeFactory) : BackgroundService
{
  private const int BatchSize = 10;
  private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    bool schemaReady = false;

    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        using (IServiceScope scope = scopeFactory.CreateScope())
        {
          if (!schemaReady)
          {
            ISearchSchemaInitializer schema = scope.ServiceProvider.GetRequiredService<ISearchSchemaInitializer>();
            await schema.EnsureSchemaAsync(stoppingToken);
            schemaReady = true;
          }

          OutboxDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<OutboxDispatcher>();
          await dispatcher.DispatchBatchAsync(BatchSize, stoppingToken);
        }
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        break;
      }
      catch (Exception ex)
      {
        LogBatchFailed(logger, ex);
      }

      try
      {
        await Task.Delay(PollInterval, stoppingToken);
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