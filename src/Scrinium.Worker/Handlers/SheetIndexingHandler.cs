using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Worker.Handlers;

/// <summary>Indexes a sheet (with its ACL tokens) in the search projection.</summary>
public sealed partial class SheetIndexingHandler(
  ISheetRepository sheetRepository,
  ISearchService searchService,
  ILogger<SheetIndexingHandler> logger) : IOutboxMessageHandler
{
  public string MessageType => OutboxMessageTypes.SheetIndexed;

  public async Task HandleAsync(string payload, CancellationToken ct)
  {
    if (!OutboxPayload.TryReadEntityId(payload, out Identity? sheetId) || sheetId is null)
    {
      throw new FormatException($"Invalid {MessageType} payload.");
    }

    Sheet? sheet = await sheetRepository.GetByIdAsync(sheetId, ct);
    if (sheet == null)
    {
      // Deleted before it was indexed; nothing to do.
      LogSheetNotFound(logger, sheetId.Value);
      return;
    }

    await searchService.IndexSheetAsync(sheet, ct);
    LogSheetIndexed(logger, sheetId.Value);
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Sheet {Id} not found for indexing")]
  private static partial void LogSheetNotFound(ILogger logger, Guid id);

  [LoggerMessage(Level = LogLevel.Information, Message = "Indexed sheet {Id}")]
  private static partial void LogSheetIndexed(ILogger logger, Guid id);
}