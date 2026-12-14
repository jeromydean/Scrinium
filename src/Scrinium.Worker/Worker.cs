using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Worker;

public class Worker(
  ILogger<Worker> logger,
  IServiceScopeFactory scopeFactory,
  IEnumerable<IOutboxMessageHandler> handlers) : BackgroundService
{
  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        using (IServiceScope scope = scopeFactory.CreateScope())
        {
          IOutboxRepository outboxRepository = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();
          IEnumerable<OutboxMessage> unprocessedMessages = await outboxRepository.GetUnprocessedAsync(10, stoppingToken);

          foreach (OutboxMessage message in unprocessedMessages)
          {
            if (logger.IsEnabled(LogLevel.Information))
            {
              logger.LogInformation("Processing outbox message: {Type} (ID: {Id})", message.Type, message.Id);
            }

            IOutboxMessageHandler? handler = handlers.FirstOrDefault(h => h.MessageType == message.Type);
            if (handler != null)
            {
              try
              {
                await handler.HandleAsync(message.Payload, stoppingToken);
                await outboxRepository.MarkAsProcessedAsync(message.Id, stoppingToken);
              }
              catch (Exception ex)
              {
                if (logger.IsEnabled(LogLevel.Error))
                {
                  logger.LogError(ex, "Error occurred while handling message: {Type} (ID: {Id})", message.Type, message.Id);
                }
              }
            }
            else
            {
              if (logger.IsEnabled(LogLevel.Warning))
              {
                logger.LogWarning("No handler found for message type: {Type}", message.Type);
              }
              // We should probably mark it as failed or something, but let's just skip for now 
              // to avoid infinite loops if we don't handle errors well. 
              // Actually, a real implementation would have a retry mechanism and max retries.
            }
          }
        }
      }
      catch (Exception ex)
      {
        if (logger.IsEnabled(LogLevel.Error))
        {
          logger.LogError(ex, "Error occurred while processing outbox messages.");
        }
      }

      await Task.Delay(5000, stoppingToken);
    }
  }
}