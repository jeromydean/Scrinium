using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Worker.Handlers;

/// <summary>
/// Keeps the search index in step with the sheets and bundles. It works from state, not from the message
/// type: it collects the sheets and bundles a batch names, loads what exists now, indexes what exists and
/// removes what doesn't, all in one index update.
/// </summary>
/// <remarks>
/// <para>
/// A sheet is indexed under its current bundle with its own fields, its bundle's document number and
/// access tokens, and its original file's name, type, size and metadata (following a conversion to its
/// original). The index has no bundle document: a bundle event (<c>BundleIndexed</c>, sent when a bundle
/// is created, changes its ACL or document number, or is merged) re-indexes every current sheet of the
/// bundle, so their copies of its tokens and number stay current; a bundle that no longer exists has all
/// its sheets deleted from the index. A sheet event names the bundle the sheet's document may be filed
/// under; when the sheet has left that bundle (or is gone), that document is deleted.
/// </para>
/// <para>
/// The batch's sheets and bundles are locked (<see cref="IIndexWriteLock"/>) from before their state is
/// read until the index update returns, so two Workers can't write one entity's old state over its new
/// state. A batch costs at most eight reads (the bundles' sheet ids, sheets, bundles, files, missing
/// originals, metadata, the bundles' page counts, the active rebuild).
/// </para>
/// <para>
/// During a search index rebuild (ADMIN-1) every write also goes to the rebuild's target from the moment it is
/// building; while the live index's mapping is out of date only the target is written (the Worker's gate keeps
/// the indexer idle until a rebuild is building).
/// </para>
/// </remarks>
public sealed partial class SearchIndexConsumer : IOutboxConsumer
{
  private readonly ISheetRepository _sheetRepository;
  private readonly IBundleRepository _bundleRepository;
  private readonly SheetIndexEntryBuilder _entryBuilder;
  private readonly ISearchService _searchService;
  private readonly IIndexWriteLock _writeLock;
  private readonly ISearchIndexRebuildRepository _rebuilds;
  private readonly SearchMappingState _mapping;
  private readonly ILogger<SearchIndexConsumer> _logger;

  /// <summary>Creates the consumer.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public SearchIndexConsumer(
    ISheetRepository sheetRepository,
    IBundleRepository bundleRepository,
    SheetIndexEntryBuilder entryBuilder,
    ISearchService searchService,
    IIndexWriteLock writeLock,
    ISearchIndexRebuildRepository rebuilds,
    SearchMappingState mapping,
    ILogger<SearchIndexConsumer> logger)
  {
    ArgumentNullException.ThrowIfNull(sheetRepository);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(entryBuilder);
    ArgumentNullException.ThrowIfNull(searchService);
    ArgumentNullException.ThrowIfNull(writeLock);
    ArgumentNullException.ThrowIfNull(rebuilds);
    ArgumentNullException.ThrowIfNull(mapping);
    ArgumentNullException.ThrowIfNull(logger);
    _sheetRepository = sheetRepository;
    _bundleRepository = bundleRepository;
    _entryBuilder = entryBuilder;
    _searchService = searchService;
    _writeLock = writeLock;
    _rebuilds = rebuilds;
    _mapping = mapping;
    _logger = logger;
  }

  /// <inheritdoc />
  public string Name => OutboxSubscriptions.SearchIndexer;

  /// <inheritdoc />
  /// <remarks>
  /// A message fails on its own when its payload is invalid, when its sheet's source file (or the original
  /// it was converted from) is missing, or when the index rejects its sheet or bundle. If the index rejects
  /// the batch, each sheet and bundle is sent again on its own, so one bad document doesn't fail the others.
  /// </remarks>
  public async Task<IReadOnlyList<DeliveryOutcome>> HandleBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(messages);

    Dictionary<Identity, string> messageErrors = new();
    Dictionary<Identity, Identity> entityOfMessage = new();
    List<SheetDocumentKey> sheetEvents = [];
    HashSet<Identity> bundleIds = [];
    foreach (OutboxMessage message in messages)
    {
      if (message.Type is OutboxMessageTypes.SheetIndexed or OutboxMessageTypes.SheetRemoved)
      {
        if (OutboxPayload.TryReadSheet(message.Payload, out SheetDocumentKey? key) && key is not null)
        {
          entityOfMessage[message.Id] = key.SheetId;
          sheetEvents.Add(key);
        }
        else
        {
          messageErrors[message.Id] = $"Invalid {message.Type} payload.";
        }
      }
      else if (message.Type is OutboxMessageTypes.BundleIndexed)
      {
        if (OutboxPayload.TryReadEntityId(message.Payload, out Identity? bundleId) && bundleId is not null)
        {
          entityOfMessage[message.Id] = bundleId;
          bundleIds.Add(bundleId);
        }
        else
        {
          messageErrors[message.Id] = $"Invalid {message.Type} payload.";
        }
      }
      else
      {
        messageErrors[message.Id] = $"The search indexer does not handle message type '{message.Type}'.";
      }
    }

    // One error per sheet or bundle; one without an error succeeded.
    Dictionary<Identity, string> entityErrors = entityOfMessage.Count == 0
      ? new()
      : await IndexAsync(sheetEvents, bundleIds, ct);

    List<DeliveryOutcome> outcomes = new(messages.Count);
    foreach (OutboxMessage message in messages)
    {
      string? error = messageErrors.GetValueOrDefault(message.Id)
        ?? (entityOfMessage.TryGetValue(message.Id, out Identity? entityId) ? entityErrors.GetValueOrDefault(entityId) : null);
      outcomes.Add(error is null ? DeliveryOutcome.Success(message.Id) : DeliveryOutcome.Failure(message.Id, error));
    }

    return outcomes;
  }

  private async Task<Dictionary<Identity, string>> IndexAsync(List<SheetDocumentKey> sheetEvents, HashSet<Identity> bundleIds, CancellationToken ct)
  {
    List<Identity> sheetIds = sheetEvents.Select(e => e.SheetId).Distinct().ToList();

    // The sheets of the named bundles, as they are before the lock. A sheet that joins one later sends
    // its own event; one that leaves is indexed under the bundle it is in once loaded.
    Dictionary<Identity, List<Identity>> bundleSheetIds = bundleIds.ToDictionary(id => id, _ => new List<Identity>());
    if (bundleIds.Count > 0)
    {
      foreach (SheetDocumentKey key in await _sheetRepository.GetKeysInBundlesAsync(bundleIds, ct))
      {
        if (bundleSheetIds.TryGetValue(key.BundleId, out List<Identity>? ids))
        {
          ids.Add(key.SheetId);
        }
      }
    }

    List<Identity> allSheetIds = sheetIds.Concat(bundleSheetIds.Values.SelectMany(ids => ids)).Distinct().ToList();
    List<Identity> lockKeys = [.. allSheetIds, .. bundleIds];

    // Hold the keys from before the state is read until the index has it.
    await using (await _writeLock.AcquireAsync(lockKeys, ct))
    {
      Dictionary<Identity, string> errors = new();
      Dictionary<Identity, Sheet> sheets = allSheetIds.Count == 0
        ? new()
        : (await _sheetRepository.GetByIdsAsync(allSheetIds, ct)).ToDictionary(s => s.Id);

      // A sheet's document number and access tokens are its bundle's: load those bundles with the ones the batch names.
      List<Identity> neededBundleIds = bundleIds.Concat(sheets.Values.Select(s => s.BundleId)).Distinct().ToList();
      Dictionary<Identity, Bundle> bundles = neededBundleIds.Count == 0
        ? new()
        : (await _bundleRepository.GetByIdsAsync(neededBundleIds, ct)).ToDictionary(b => b.Id);

      // Entries of every loaded sheet; problems with a sheet's file or bundle are charged to the event that wanted it.
      SheetIndexEntries built = await _entryBuilder.BuildAsync(sheets.Values.ToList(), bundles, ct);

      List<IndexPart> parts = [];
      foreach (Identity sheetId in sheetIds)
      {
        sheets.TryGetValue(sheetId, out Sheet? sheet);

        // Documents filed under a bundle the sheet is no longer in (it moved, or it is gone).
        List<SheetDocumentKey> stale = sheetEvents
          .Where(e => e.SheetId == sheetId && e.BundleId != sheet?.BundleId)
          .Distinct()
          .ToList();

        SheetIndexEntry? entry = sheet is null ? null : built.Entries.GetValueOrDefault(sheetId);
        if (sheet is not null && entry is null)
        {
          // Its file, original or bundle is missing; the error says which. Its stale documents wait for the retry.
          errors[sheetId] = built.Problems[sheetId];
          continue;
        }

        parts.Add(new IndexPart(sheetId, new SearchIndexBatch(entry is null ? [] : [entry], stale, [])));
      }

      HashSet<Identity> ownEvents = sheetIds.ToHashSet();
      foreach (Identity bundleId in bundleIds)
      {
        if (!bundles.ContainsKey(bundleId))
        {
          // A deleted bundle takes every sheet still filed under it out of the index.
          parts.Add(new IndexPart(bundleId, new SearchIndexBatch([], [], [bundleId])));
          continue;
        }

        // Its sheets that are still in it and have no event of their own in this batch.
        List<SheetIndexEntry> entries = [];
        foreach (Identity sheetId in bundleSheetIds[bundleId].Where(id => !ownEvents.Contains(id)))
        {
          if (!sheets.TryGetValue(sheetId, out Sheet? sheet) || sheet.BundleId != bundleId)
          {
            continue;
          }

          if (built.Entries.TryGetValue(sheetId, out SheetIndexEntry? entry))
          {
            entries.Add(entry);
          }
          else
          {
            errors[bundleId] = built.Problems[sheetId];
          }
        }

        if (!errors.ContainsKey(bundleId))
        {
          parts.Add(new IndexPart(bundleId, new SearchIndexBatch(entries, [], [])));
        }
      }

      await UpdateAsync(parts, errors, ct);
      int written = parts.Count(p => !errors.ContainsKey(p.EntityId));
      LogBatchIndexed(_logger, written, errors.Count);
      return errors;
    }
  }

  // Sends every part as one update. If the index rejects it, sends each part on its own and records only
  // the parts that still fail, so one document the index refuses doesn't push the others to their last attempt.
  private async Task UpdateAsync(List<IndexPart> parts, Dictionary<Identity, string> errors, CancellationToken ct)
  {
    List<IndexPart> writing = parts.Where(p => !p.Batch.IsEmpty).ToList();
    if (writing.Count == 0)
    {
      return;
    }

    // Read under the locks, so the rebuild's backfill and this batch can't both miss a change (ADMIN-1).
    IndexTargets targets = IndexTargets.For(_mapping.Status == SearchMappingStatus.OutOfDate, await _rebuilds.GetActiveAsync(ct));

    if (targets.IsEmpty)
    {
      // The mapping went out of date after the gate let this batch through, and no rebuild is building yet.
      foreach (IndexPart part in writing)
      {
        errors[part.EntityId] = "The search index mapping is out of date; the change waits for a rebuild.";
      }

      return;
    }

    try
    {
      await _searchService.UpdateAsync(Merge(writing), targets, ct);
      return;
    }
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
      if (writing.Count == 1)
      {
        errors[writing[0].EntityId] = ex.Message;
        return;
      }

      LogBatchRejected(_logger, writing.Count, ex);
    }

    foreach (IndexPart part in writing)
    {
      try
      {
        await _searchService.UpdateAsync(part.Batch, targets, ct);
      }
      catch (Exception ex) when (!ct.IsCancellationRequested)
      {
        // The dispatcher logs each failed message with its consumer and attempt.
        errors[part.EntityId] = ex.Message;
      }
    }
  }

  private static SearchIndexBatch Merge(List<IndexPart> parts) =>
    new(
      parts.SelectMany(p => p.Batch.Sheets).ToList(),
      parts.SelectMany(p => p.Batch.SheetDeletes).ToList(),
      parts.SelectMany(p => p.Batch.BundleDeletes).ToList());

  /// <summary>What one sheet or bundle of the batch writes to the index.</summary>
  private sealed record IndexPart(Identity EntityId, SearchIndexBatch Batch);

  [LoggerMessage(Level = LogLevel.Information, Message = "Indexed {Written} sheets and bundles ({Failed} failed)")]
  private static partial void LogBatchIndexed(ILogger logger, int written, int failed);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The search index rejected a batch of {Count} sheets and bundles; sending them one at a time")]
  private static partial void LogBatchRejected(ILogger logger, int count, Exception exception);
}