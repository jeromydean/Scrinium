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
/// original). A bundle event (<c>BundleIndexed</c>, sent when a bundle
/// is created, changes its ACL or document number, or is merged) re-indexes every current sheet of the
/// bundle, so their copies of its tokens and number stay current; a bundle that no longer exists has all
/// its sheets deleted from the index. A sheet event names the bundle the sheet's document may be filed
/// under; when the sheet has left that bundle (or is gone), that document is deleted.
/// </para>
/// <para>
/// Each bundle also has its own entry (SEARCH-24), which holds the texts and values of all its sheets. Any event that
/// touches a bundle (its own, or one of a sheet that is in it, was in it or left it) rewrites that entry whole from
/// PostgreSQL; a bundle without sheets loses it. A sheet whose file is missing is left out of the entry.
/// </para>
/// <para>
/// Every bundle the batch touches is locked (<see cref="IIndexWriteLock"/>) from before its state is read until the index
/// update returns, so two Workers can't write a bundle's old state over its new state. Sheets need no lock of their own:
/// a sheet's document is filed under its bundle. A sheet that moved to a bundle outside the locked ones is only removed
/// from its old one; the move wrote its own events, and those index it. A batch costs at most ten reads (the sheets'
/// bundles, the bundles' sizes, then under the lock the bundles' sheet ids, sheets, bundles, files, missing originals,
/// metadata, the bundles' page counts, the active rebuild).
/// </para>
/// <para>
/// A batch takes bundles of at most <see cref="MaxSheetsPerBatch"/> sheets together (ISSUE-21); the messages of the
/// others are postponed. When the index is unavailable, every message not yet written is postponed too and
/// <see cref="SearchOutagePause"/> keeps the indexer from claiming more for a while, so an outage uses up no attempts.
/// </para>
/// <para>
/// During a search index rebuild (ADMIN-1) every write also goes to the rebuild's target from the moment it is
/// building; while the live index's mapping is out of date only the target is written (the Worker's gate keeps
/// the indexer idle until a rebuild is building).
/// </para>
/// </remarks>
public sealed partial class SearchIndexConsumer : IOutboxConsumer
{
  /// <summary>
  /// The most sheets the bundles of one batch have together. The oldest message's bundles are taken whatever their size.
  /// </summary>
  public const int MaxSheetsPerBatch = 2000;

  private readonly ISheetRepository _sheetRepository;
  private readonly IBundleRepository _bundleRepository;
  private readonly SheetIndexEntryBuilder _entryBuilder;
  private readonly ISearchService _searchService;
  private readonly IIndexWriteLock _writeLock;
  private readonly ISearchIndexRebuildRepository _rebuilds;
  private readonly SearchMappingState _mapping;
  private readonly SearchOutagePause _pause;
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
    SearchOutagePause pause,
    ILogger<SearchIndexConsumer> logger)
  {
    ArgumentNullException.ThrowIfNull(sheetRepository);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(entryBuilder);
    ArgumentNullException.ThrowIfNull(searchService);
    ArgumentNullException.ThrowIfNull(writeLock);
    ArgumentNullException.ThrowIfNull(rebuilds);
    ArgumentNullException.ThrowIfNull(mapping);
    ArgumentNullException.ThrowIfNull(pause);
    ArgumentNullException.ThrowIfNull(logger);
    _sheetRepository = sheetRepository;
    _bundleRepository = bundleRepository;
    _entryBuilder = entryBuilder;
    _searchService = searchService;
    _writeLock = writeLock;
    _rebuilds = rebuilds;
    _mapping = mapping;
    _pause = pause;
    _logger = logger;
  }

  /// <inheritdoc />
  public string Name => OutboxSubscriptions.SearchIndexer;

  /// <inheritdoc />
  /// <remarks>
  /// A message fails on its own when its payload is invalid, when its sheet's source file (or the original
  /// it was converted from) is missing, or when the index rejects its sheet or bundle. If the index rejects
  /// the batch, each sheet and bundle is sent again on its own, so one bad document doesn't fail the others. A
  /// bundle's entry is sent on its own too; when it is rejected, every message of the batch that touched the bundle fails.
  /// A message is postponed when its bundles don't fit in the batch or the index is unavailable.
  /// </remarks>
  public async Task<IReadOnlyList<DeliveryOutcome>> HandleBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(messages);

    Dictionary<Identity, string> messageErrors = new();
    List<Change> changes = [];
    foreach (OutboxMessage message in messages)
    {
      if (message.Type is OutboxMessageTypes.SheetIndexed or OutboxMessageTypes.SheetRemoved)
      {
        if (OutboxPayload.TryReadSheet(message.Payload, out SheetDocumentKey? key) && key is not null)
        {
          changes.Add(new Change(message.Id, key.SheetId, key));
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
          changes.Add(new Change(message.Id, bundleId, null));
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

    // The changes this batch has room for; without a result of their own they succeeded.
    Dictionary<Identity, Change> taken = new();
    IndexResult result = new();
    if (changes.Count > 0)
    {
      (List<Change> fitting, HashSet<Identity> lockedBundleIds) = await TakeWhatFitsAsync(changes, ct);
      taken = fitting.ToDictionary(c => c.MessageId);
      result = await IndexAsync(
        fitting.Select(c => c.Sheet).OfType<SheetDocumentKey>().ToList(),
        fitting.Where(c => c.Sheet is null).Select(c => c.EntityId).ToHashSet(),
        lockedBundleIds,
        ct);
    }

    List<DeliveryOutcome> outcomes = new(messages.Count);
    foreach (OutboxMessage message in messages)
    {
      if (messageErrors.TryGetValue(message.Id, out string? invalid))
      {
        outcomes.Add(DeliveryOutcome.Failure(message.Id, invalid));
      }
      else if (!taken.TryGetValue(message.Id, out Change? change))
      {
        outcomes.Add(DeliveryOutcome.Postponed(message.Id));
      }
      else if (result.Errors.TryGetValue(change.EntityId, out string? error))
      {
        outcomes.Add(DeliveryOutcome.Failure(message.Id, error));
      }
      else
      {
        outcomes.Add(result.Postponed.Contains(change.EntityId) ? DeliveryOutcome.Postponed(message.Id) : DeliveryOutcome.Success(message.Id));
      }
    }

    return outcomes;
  }

  // Goes through the changes, oldest first, and takes each one whose bundles still fit in MaxSheetsPerBatch. Returns them
  // with every bundle whose documents they may change: the named ones, those the sheets were filed under and those they
  // are in now. Each bundle counts with all its sheets, because its entry is built from all of them.
  private async Task<(List<Change> Taken, HashSet<Identity> BundleIds)> TakeWhatFitsAsync(List<Change> changes, CancellationToken ct)
  {
    List<Identity> sheetIds = changes.Where(c => c.Sheet is not null).Select(c => c.EntityId).Distinct().ToList();
    Dictionary<Identity, Identity> currentBundles = sheetIds.Count == 0
      ? new()
      : (await _sheetRepository.GetKeysAsync(sheetIds, ct)).ToDictionary(k => k.SheetId, k => k.BundleId);

    List<(Change Change, HashSet<Identity> BundleIds)> touching = changes.ConvertAll(change =>
    {
      HashSet<Identity> bundleIds = [change.Sheet?.BundleId ?? change.EntityId];
      if (change.Sheet is not null && currentBundles.TryGetValue(change.EntityId, out Identity? current))
      {
        bundleIds.Add(current);
      }

      return (change, bundleIds);
    });
    IReadOnlyDictionary<Identity, int> sizes = await _sheetRepository.CountInBundlesAsync(touching.SelectMany(t => t.BundleIds).ToHashSet(), ct);

    List<Change> taken = [];
    HashSet<Identity> takenBundleIds = [];
    long sheets = 0;
    foreach ((Change change, HashSet<Identity> bundleIds) in touching)
    {
      long added = bundleIds.Where(id => !takenBundleIds.Contains(id)).Sum(id => (long)sizes.GetValueOrDefault(id));
      if (taken.Count > 0 && added > 0 && sheets + added > MaxSheetsPerBatch)
      {
        continue;
      }

      taken.Add(change);
      takenBundleIds.UnionWith(bundleIds);
      sheets += added;
    }

    return (taken, takenBundleIds);
  }

  // entryBundleIds holds every bundle whose entry this batch may change, bundleIds only those with an event of their own.
  private async Task<IndexResult> IndexAsync(List<SheetDocumentKey> sheetEvents, HashSet<Identity> bundleIds, HashSet<Identity> entryBundleIds, CancellationToken ct)
  {
    List<Identity> sheetIds = sheetEvents.Select(e => e.SheetId).Distinct().ToList();

    // Hold the bundles from before their state is read until the index has it.
    await using (await _writeLock.AcquireAsync(entryBundleIds, ct))
    {
      IndexResult result = new();
      Dictionary<Identity, string> errors = result.Errors;

      // An entry is written whole, so the bundles' sheets are read again under the lock: a sheet that joined since the
      // changes were taken would be missing from the entry, and its own event may already have been handled.
      IReadOnlyList<SheetDocumentKey> currentKeys = await _sheetRepository.GetKeysInBundlesAsync(entryBundleIds, ct);
      List<Identity> allSheetIds = sheetIds.Concat(currentKeys.Select(k => k.SheetId)).Distinct().ToList();
      Dictionary<Identity, Sheet> sheets = allSheetIds.Count == 0
        ? new()
        // A sheet that moved to a bundle this batch doesn't hold counts as gone here: another Worker may be writing
        // that bundle, and the move's own events index the sheet there.
        : (await _sheetRepository.GetByIdsAsync(allSheetIds, ct)).Where(s => entryBundleIds.Contains(s.BundleId)).ToDictionary(s => s.Id);

      // A sheet's document number and access tokens are its bundle's.
      Dictionary<Identity, Bundle> bundles = (await _bundleRepository.GetByIdsAsync(entryBundleIds, ct)).ToDictionary(b => b.Id);

      // Entries of every loaded sheet; problems with a sheet's file or bundle are charged to the event that wanted it.
      SheetIndexEntries built = await _entryBuilder.BuildAsync(sheets.Values.ToList(), bundles, ct);
      ILookup<Identity, Sheet> sheetsInBundle = sheets.Values.ToLookup(s => s.BundleId);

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

        parts.Add(new IndexPart([sheetId], new SearchIndexBatch(entry is null ? [] : [entry], stale, [])));
      }

      HashSet<Identity> ownEvents = sheetIds.ToHashSet();
      foreach (Identity bundleId in bundleIds)
      {
        if (!bundles.ContainsKey(bundleId))
        {
          // A deleted bundle takes its entry and every sheet still filed under it out of the index.
          parts.Add(new IndexPart([bundleId], new SearchIndexBatch([], [], [bundleId])));
          continue;
        }

        // Its sheets that have no event of their own in this batch.
        List<SheetIndexEntry> entries = [];
        foreach (Sheet sheet in sheetsInBundle[bundleId].Where(s => !ownEvents.Contains(s.Id)))
        {
          if (built.Entries.TryGetValue(sheet.Id, out SheetIndexEntry? entry))
          {
            entries.Add(entry);
          }
          else
          {
            errors[bundleId] = built.Problems[sheet.Id];
          }
        }

        if (!errors.ContainsKey(bundleId))
        {
          parts.Add(new IndexPart([bundleId], new SearchIndexBatch(entries, [], [])));
        }
      }

      foreach (Identity bundleId in entryBundleIds)
      {
        // The messages that wait for this entry: the bundle's own and those of sheets that are or were in it.
        List<Identity> owners = sheetEvents
          .Where(e => e.BundleId == bundleId || sheets.GetValueOrDefault(e.SheetId)?.BundleId == bundleId)
          .Select(e => e.SheetId)
          .Append(bundleId)
          .Where(id => (ownEvents.Contains(id) || bundleIds.Contains(id)) && !errors.ContainsKey(id))
          .Distinct()
          .ToList();
        if (owners.Count > 0 && BuildEntryBatch(bundleId, bundles.ContainsKey(bundleId), bundleIds.Contains(bundleId), sheetsInBundle[bundleId], built) is SearchIndexBatch batch)
        {
          parts.Add(new IndexPart(owners, batch));
        }
      }

      await UpdateAsync(parts, result, ct);
      int written = sheetIds.Count + bundleIds.Count - errors.Keys.Union(result.Postponed).Count();
      LogBatchIndexed(_logger, written, errors.Count);
      return result;
    }
  }

  // What happens to one bundle's entry, or null when nothing should.
  private static SearchIndexBatch? BuildEntryBatch(Identity bundleId, bool exists, bool isNamed, IEnumerable<Sheet> sheets, SheetIndexEntries built)
  {
    List<Sheet> current = sheets.ToList();
    if (!exists || current.Count == 0)
    {
      // A deleted bundle that has its own event already takes its entry with it.
      return !exists && isNamed ? null : SearchIndexBatch.Empty with { BundleEntryDeletes = [bundleId] };
    }

    IReadOnlyList<BundleIndexEntry> entries = BundleIndexEntry.FromSheets(current.Select(s => built.Entries.GetValueOrDefault(s.Id)).OfType<SheetIndexEntry>());
    return entries.Count == 0 ? null : SearchIndexBatch.Empty with { Bundles = entries };
  }

  // Sends every part as one update. If the index rejects it, sends each part on its own and records only
  // the parts that still fail, so one document the index refuses doesn't push the others to their last attempt.
  // If the index is unavailable, sends nothing more, postpones what wasn't written and starts the pause (ISSUE-21).
  private async Task UpdateAsync(List<IndexPart> parts, IndexResult result, CancellationToken ct)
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
        Charge(part, "The search index mapping is out of date; the change waits for a rebuild.", result.Errors);
      }

      return;
    }

    try
    {
      await _searchService.UpdateAsync(Merge(writing), targets, ct);
      _pause.Reset();
      return;
    }
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
      if (await IsOutageAsync(ex, targets, ct))
      {
        Postpone(writing, result, ex);
        return;
      }

      if (writing.SelectMany(p => p.EntityIds).Distinct().Count() == 1)
      {
        // Everything belongs to one sheet or bundle: sending it in parts can't save another one.
        Charge(writing[0], ex.Message, result.Errors);
        return;
      }

      LogBatchRejected(_logger, writing.Count, ex);
    }

    for (int i = 0; i < writing.Count; i++)
    {
      try
      {
        await _searchService.UpdateAsync(writing[i].Batch, targets, ct);
        _pause.Reset();
      }
      catch (Exception ex) when (!ct.IsCancellationRequested)
      {
        if (await IsOutageAsync(ex, targets, ct))
        {
          Postpone(writing[i..], result, ex);
          return;
        }

        // The dispatcher logs each failed message with its consumer and attempt.
        Charge(writing[i], ex.Message, result.Errors);
      }
    }
  }

  // An overloaded index refuses whatever it is sent. After any other missing answer the index is asked for a sign of life:
  // if it gives one, the update itself is the problem and must count, or it would hold up the queue forever.
  private async Task<bool> IsOutageAsync(Exception exception, IndexTargets targets, CancellationToken ct) =>
    exception is SearchUnavailableException unavailable
      && (unavailable.IsOverloaded || !await _searchService.IsAvailableAsync(targets, ct));

  private void Postpone(List<IndexPart> parts, IndexResult result, Exception cause)
  {
    result.Postponed.UnionWith(parts.SelectMany(p => p.EntityIds));
    TimeSpan pause = _pause.Start();
    LogOutage(_logger, result.Postponed.Count, pause.TotalSeconds, cause);
  }

  // Fails every message that waits for this part; the first error of each is kept.
  private static void Charge(IndexPart part, string errorMessage, Dictionary<Identity, string> errors)
  {
    foreach (Identity entityId in part.EntityIds)
    {
      errors.TryAdd(entityId, errorMessage);
    }
  }

  private static SearchIndexBatch Merge(List<IndexPart> parts) =>
    new(
      parts.SelectMany(p => p.Batch.Sheets).ToList(),
      parts.SelectMany(p => p.Batch.SheetDeletes).ToList(),
      parts.SelectMany(p => p.Batch.BundleDeletes).ToList())
    {
      Bundles = parts.SelectMany(p => p.Batch.Bundles).ToList(),
      BundleEntryDeletes = parts.SelectMany(p => p.Batch.BundleEntryDeletes).ToList(),
    };

  /// <summary>One valid message: the sheet or bundle it is about, and for a sheet the document it names.</summary>
  private sealed record Change(Identity MessageId, Identity EntityId, SheetDocumentKey? Sheet);

  /// <summary>The sheets and bundles that failed, with why, and those that wait for the index; an error wins over a wait.</summary>
  private sealed class IndexResult
  {
    public Dictionary<Identity, string> Errors { get; } = new();

    public HashSet<Identity> Postponed { get; } = [];
  }

  /// <summary>One piece of the batch's writes and the sheets and bundles whose messages fail when it does.</summary>
  private sealed record IndexPart(IReadOnlyList<Identity> EntityIds, SearchIndexBatch Batch);

  [LoggerMessage(Level = LogLevel.Information, Message = "Indexed {Written} sheets and bundles ({Failed} failed)")]
  private static partial void LogBatchIndexed(ILogger logger, int written, int failed);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The search index rejected a batch of {Count} sheets and bundles; sending them one at a time")]
  private static partial void LogBatchRejected(ILogger logger, int count, Exception exception);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The search index is unavailable: {Count} sheets and bundles wait and keep their attempts; the indexer pauses for {Seconds} s")]
  private static partial void LogOutage(ILogger logger, int count, double seconds, Exception exception);
}