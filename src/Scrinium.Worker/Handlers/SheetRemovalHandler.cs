using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Worker.Handlers;

public class SheetRemovalHandler(
  ISearchService searchService,
  ILogger<SheetRemovalHandler> logger) : IOutboxMessageHandler
{
  public string MessageType => OutboxMessageTypes.SheetRemoved;

  public async Task HandleAsync(string payload, CancellationToken ct)
  {
    try
    {
      using JsonDocument doc = JsonDocument.Parse(payload);
      if (!doc.RootElement.TryGetProperty("id", out JsonElement idProperty))
      {
        logger.LogError("Payload missing 'id' property: {Payload}", payload);
        return;
      }

      string idString = idProperty.GetString() ?? throw new InvalidOperationException("ID is null");
      Identity sheetId = new Identity(Guid.Parse(idString));

      await searchService.RemoveSheetAsync(sheetId, ct);
      logger.LogInformation("Successfully removed sheet {Id} from index.", sheetId);
    }
    catch (Exception ex)
    {
      logger.LogError(ex, "Failed to handle SheetRemoved message: {Payload}", payload);
      throw;
    }
  }
}
