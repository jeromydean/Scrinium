using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Worker.Handlers;

/// <summary>
/// Keeps the search index in step with the sheets. It works from state, not from the message type: it
/// collects the sheet ids a batch names, loads what exists now, indexes the sheets that exist and removes
/// the ones that don't, all in one index update.
/// </summary>
/// <remarks>
/// A sheet is indexed with its own fields, its bundle's document number (from its root, for a child), and
/// its original file's name, type, size and metadata (following a conversion to its original). A root
/// sheet also carries its ACL tokens, which the search joins every sheet of the bundle to. A batch costs
/// at most five reads (sheets, missing roots, files, missing originals, metadata), whatever its size.
/// </remarks>
public sealed partial class SearchIndexConsumer : IOutboxConsumer
{
  private readonly ISheetRepository _sheetRepository;
  private readonly ISourceFileRepository _sourceFileRepository;
  private readonly ISearchService _searchService;
  private readonly ILogger<SearchIndexConsumer> _logger;

  public SearchIndexConsumer(
    ISheetRepository sheetRepository,
    ISourceFileRepository sourceFileRepository,
    ISearchService searchService,
    ILogger<SearchIndexConsumer> logger)
  {
    ArgumentNullException.ThrowIfNull(sheetRepository);
    ArgumentNullException.ThrowIfNull(sourceFileRepository);
    ArgumentNullException.ThrowIfNull(searchService);
    ArgumentNullException.ThrowIfNull(logger);
    _sheetRepository = sheetRepository;
    _sourceFileRepository = sourceFileRepository;
    _searchService = searchService;
    _logger = logger;
  }

  /// <inheritdoc />
  public string Name => OutboxSubscriptions.SearchIndexer;

  /// <inheritdoc />
  /// <remarks>
  /// A message fails on its own when its payload is invalid, when its sheet's source file (or the original
  /// it was converted from) is missing, or when the index rejects its sheet. If the index rejects the batch,
  /// each sheet is sent again on its own, so one bad document doesn't fail the others.
  /// </remarks>
  public async Task<IReadOnlyList<DeliveryOutcome>> HandleBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(messages);

    Dictionary<Identity, string> messageErrors = new();
    Dictionary<Identity, Identity> sheetOfMessage = new();
    foreach (OutboxMessage message in messages)
    {
      if (message.Type is not (OutboxMessageTypes.SheetIndexed or OutboxMessageTypes.SheetRemoved))
      {
        messageErrors[message.Id] = $"The search indexer does not handle message type '{message.Type}'.";
      }
      else if (!OutboxPayload.TryReadEntityId(message.Payload, out Identity? sheetId) || sheetId is null)
      {
        messageErrors[message.Id] = $"Invalid {message.Type} payload.";
      }
      else
      {
        sheetOfMessage[message.Id] = sheetId;
      }
    }

    // One error per sheet; a sheet without one succeeded.
    Dictionary<Identity, string> sheetErrors = sheetOfMessage.Count == 0
      ? new()
      : await IndexSheetsAsync(sheetOfMessage.Values.Distinct().ToList(), ct);

    List<DeliveryOutcome> outcomes = new(messages.Count);
    foreach (OutboxMessage message in messages)
    {
      string? error = messageErrors.GetValueOrDefault(message.Id)
        ?? (sheetOfMessage.TryGetValue(message.Id, out Identity? sheetId) ? sheetErrors.GetValueOrDefault(sheetId) : null);
      outcomes.Add(error is null ? DeliveryOutcome.Success(message.Id) : DeliveryOutcome.Failure(message.Id, error));
    }

    return outcomes;
  }

  private async Task<Dictionary<Identity, string>> IndexSheetsAsync(IReadOnlyList<Identity> sheetIds, CancellationToken ct)
  {
    Dictionary<Identity, string> errors = new();
    Dictionary<Identity, Sheet> sheets = (await _sheetRepository.GetByIdsAsync(sheetIds, ct)).ToDictionary(s => s.Id);

    // A child's document number is its root's; load the roots the batch didn't already bring.
    Dictionary<Identity, Sheet> roots = sheets.Values.Where(s => s.IsRoot).ToDictionary(s => s.Id);
    List<Identity> missingRootIds = sheets.Values.Where(s => s.IsChild && !roots.ContainsKey(s.RootId)).Select(s => s.RootId).Distinct().ToList();
    if (missingRootIds.Count > 0)
    {
      foreach (Sheet root in await _sheetRepository.GetByIdsAsync(missingRootIds, ct))
      {
        roots[root.Id] = root;
      }
    }

    Dictionary<Identity, SourceFile> originals = await LoadOriginalsAsync(sheets.Values.ToList(), errors, ct);
    IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>> metadata = originals.Count == 0
      ? new Dictionary<Identity, IReadOnlyList<SourceFileMetadata>>()
      : await _sourceFileRepository.GetMetadataForFilesAsync(originals.Values.Select(f => f.Id).Distinct().ToList(), ct);

    List<SheetIndexEntry> upserts = [];
    List<Identity> deletes = [];
    foreach (Identity sheetId in sheetIds)
    {
      if (!sheets.TryGetValue(sheetId, out Sheet? sheet))
      {
        // Gone (removed, or deleted before it was indexed): take it out of the index.
        deletes.Add(sheetId);
        continue;
      }

      if (!originals.TryGetValue(sheet.Id, out SourceFile? original))
      {
        // Its file or original is missing; LoadOriginalsAsync recorded why.
        continue;
      }

      long? documentNumber = sheet.IsRoot ? sheet.DocumentNumber : roots.GetValueOrDefault(sheet.RootId)?.DocumentNumber;
      List<MetadataEntry> entries = metadata.TryGetValue(original.Id, out IReadOnlyList<SourceFileMetadata>? rows)
        ? rows.Select(r => new MetadataEntry(r.Key, r.Value)).ToList()
        : [];
      upserts.Add(new SheetIndexEntry(sheet, documentNumber, original, entries));
    }

    await UpdateAsync(upserts, deletes, errors, ct);
    int indexed = upserts.Count(e => !errors.ContainsKey(e.Sheet.Id));
    int removed = deletes.Count(id => !errors.ContainsKey(id));
    LogBatchIndexed(_logger, indexed, removed, errors.Count);
    return errors;
  }

  // Maps each sheet id to its original file: its own source file, or the file a conversion was made from.
  // A sheet whose file (or original) is missing gets an error instead, as the per-message handler threw.
  private async Task<Dictionary<Identity, SourceFile>> LoadOriginalsAsync(List<Sheet> sheets, Dictionary<Identity, string> errors, CancellationToken ct)
  {
    Dictionary<Identity, SourceFile> originals = new();
    if (sheets.Count == 0)
    {
      return originals;
    }

    Dictionary<Identity, SourceFile> files = (await _sourceFileRepository.GetByIdsAsync(sheets.Select(s => s.SourceFileId).Distinct().ToList(), ct))
      .ToDictionary(f => f.Id);
    List<Identity> missingOriginalIds = files.Values
      .Select(f => f.ConvertedFromId)
      .OfType<Identity>()
      .Where(id => !files.ContainsKey(id))
      .Distinct()
      .ToList();
    if (missingOriginalIds.Count > 0)
    {
      foreach (SourceFile original in await _sourceFileRepository.GetByIdsAsync(missingOriginalIds, ct))
      {
        files[original.Id] = original;
      }
    }

    foreach (Sheet sheet in sheets)
    {
      if (!files.TryGetValue(sheet.SourceFileId, out SourceFile? file))
      {
        errors[sheet.Id] = $"Source file {sheet.SourceFileId.Value} of sheet {sheet.Id.Value} was not found.";
      }
      else if (file.ConvertedFromId is not Identity originalId)
      {
        originals[sheet.Id] = file;
      }
      else if (files.TryGetValue(originalId, out SourceFile? original))
      {
        originals[sheet.Id] = original;
      }
      else
      {
        errors[sheet.Id] = $"Original file {originalId.Value} of conversion {file.Id.Value} was not found.";
      }
    }

    return originals;
  }

  // Sends the batch as one update. If the index rejects it, sends each sheet on its own and records only the
  // sheets that still fail, so one document the index refuses doesn't push the others to their last attempt.
  private async Task UpdateAsync(List<SheetIndexEntry> upserts, List<Identity> deletes, Dictionary<Identity, string> errors, CancellationToken ct)
  {
    if (upserts.Count == 0 && deletes.Count == 0)
    {
      return;
    }

    try
    {
      await _searchService.UpdateSheetsAsync(upserts, deletes, ct);
      return;
    }
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
      if (upserts.Count + deletes.Count == 1)
      {
        Identity only = upserts.Count == 1 ? upserts[0].Sheet.Id : deletes[0];
        errors[only] = ex.Message;
        return;
      }

      LogBatchRejected(_logger, upserts.Count + deletes.Count, ex);
    }

    foreach (SheetIndexEntry entry in upserts)
    {
      await UpdateOneAsync(entry.Sheet.Id, [entry], [], errors, ct);
    }

    foreach (Identity id in deletes)
    {
      await UpdateOneAsync(id, [], [id], errors, ct);
    }
  }

  private async Task UpdateOneAsync(Identity sheetId, IReadOnlyList<SheetIndexEntry> upserts, IReadOnlyList<Identity> deletes, Dictionary<Identity, string> errors, CancellationToken ct)
  {
    try
    {
      await _searchService.UpdateSheetsAsync(upserts, deletes, ct);
    }
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
      // The dispatcher logs each failed message with its consumer and attempt.
      errors[sheetId] = ex.Message;
    }
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Indexed {Indexed} sheets and removed {Removed} from the index ({Failed} failed)")]
  private static partial void LogBatchIndexed(ILogger logger, int indexed, int removed, int failed);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The search index rejected a batch of {Count} sheets; sending them one at a time")]
  private static partial void LogBatchRejected(ILogger logger, int count, Exception exception);
}