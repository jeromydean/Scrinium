using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Worker.Handlers;

/// <summary>Removes a sheet from the search projection.</summary>
public sealed partial class SheetRemovalHandler(
  ISearchService searchService,
  ILogger<SheetRemovalHandler> logger) : IOutboxMessageHandler
{
  public string MessageType => OutboxMessageTypes.SheetRemoved;

  public async Task HandleAsync(string payload, CancellationToken ct)
  {
    if (!OutboxPayload.TryReadEntityId(payload, out Identity? sheetId) || sheetId is null)
    {
      throw new FormatException($"Invalid {MessageType} payload.");
    }

    await searchService.RemoveSheetAsync(sheetId, ct);
    LogSheetRemoved(logger, sheetId.Value);
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Removed sheet {Id} from the index")]
  private static partial void LogSheetRemoved(ILogger logger, Guid id);
}