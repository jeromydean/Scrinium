using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Worker.Handlers;

public class SheetIndexingHandler(
  ISheetRepository sheetRepository,
  ISearchService searchService,
  ILogger<SheetIndexingHandler> logger) : IOutboxMessageHandler
{
  public string MessageType => OutboxMessageTypes.SheetIndexed;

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

      Sheet? sheet = await sheetRepository.GetByIdAsync(sheetId, ct);
      if (sheet == null)
      {
        logger.LogWarning("Sheet with ID {Id} not found for indexing.", sheetId);
        return;
      }

      await searchService.IndexSheetAsync(sheet, Array.Empty<string>(), ct);
      logger.LogInformation("Successfully indexed sheet {Id}", sheetId);
    }
    catch (Exception ex)
    {
      logger.LogError(ex, "Failed to handle SheetIndexed message: {Payload}", payload);
      throw; // Re-throw so it can be handled by the worker's retry/error logic if any
    }
  }
}
