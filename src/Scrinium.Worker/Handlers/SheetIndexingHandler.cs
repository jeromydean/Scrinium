using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Worker.Handlers;

/// <summary>
/// Indexes one sheet: its own fields, its bundle's document number (from its root, for a child), and
/// its original file's name, type, size and metadata (following a conversion to its original). A root
/// sheet also carries its ACL tokens, which the search joins every sheet of the bundle to.
/// </summary>
public sealed partial class SheetIndexingHandler(
  ISheetRepository sheetRepository,
  ISourceFileRepository sourceFileRepository,
  ISearchService searchService,
  ILogger<SheetIndexingHandler> logger) : IOutboxMessageHandler
{
  public string MessageType => OutboxMessageTypes.SheetIndexed;

  /// <exception cref="FormatException">The payload has no entity id.</exception>
  /// <exception cref="InvalidOperationException">The sheet's source file, or the original it was converted from, is missing.</exception>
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

    long? documentNumber = sheet.IsRoot
      ? sheet.DocumentNumber
      : (await sheetRepository.GetByIdAsync(sheet.RootId, ct))?.DocumentNumber;

    SourceFile original = await GetOriginalFileAsync(sheet, ct);
    IReadOnlyList<SourceFileMetadata> rows = await sourceFileRepository.GetMetadataAsync(original.Id, ct);
    List<MetadataEntry> metadata = rows.Select(r => new MetadataEntry(r.Key, r.Value)).ToList();

    await searchService.IndexSheetAsync(new SheetIndexEntry(sheet, documentNumber, original, metadata), ct);
    LogSheetIndexed(logger, sheetId.Value);
  }

  // A missing file throws, so the dispatcher retries the message and then skips it, as for any failure.
  private async Task<SourceFile> GetOriginalFileAsync(Sheet sheet, CancellationToken ct)
  {
    SourceFile file = await sourceFileRepository.GetByIdAsync(sheet.SourceFileId, ct)
      ?? throw new InvalidOperationException($"Source file {sheet.SourceFileId.Value} of sheet {sheet.Id.Value} was not found.");

    if (file.ConvertedFromId is Identity originalId)
    {
      file = await sourceFileRepository.GetByIdAsync(originalId, ct)
        ?? throw new InvalidOperationException($"Original file {originalId.Value} of conversion {file.Id.Value} was not found.");
    }

    return file;
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Sheet {Id} not found for indexing")]
  private static partial void LogSheetNotFound(ILogger logger, Guid id);

  [LoggerMessage(Level = LogLevel.Information, Message = "Indexed sheet {Id}")]
  private static partial void LogSheetIndexed(ILogger logger, Guid id);
}