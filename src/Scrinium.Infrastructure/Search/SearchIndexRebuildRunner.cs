using Microsoft.Extensions.Logging;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Health;

namespace Scrinium.Infrastructure.Search;

/// <summary>
/// Runs one search index rebuild (ADMIN-1) that the caller has claimed. Every step is saved, so a Worker that
/// claims an abandoned rebuild resumes it:
/// <list type="number">
/// <item>Requested: name the target (saved first, so a crash can't leave an index nobody deletes), create it
/// from the current mapping with the chosen shards, no replicas and no refreshes, count the sheets, and move to
/// building. From then on the indexer writes every change to the target too.</item>
/// <item>Building: copy the bundles in key order, <see cref="BundlesPerRead"/> at a time, written in chunks of
/// at most <see cref="SheetsPerChunk"/> sheets (and their bundles' entries, SEARCH-24) under the indexer's own locks, built by the indexer's own
/// <see cref="SheetIndexEntryBuilder"/>; save progress after each chunk.</item>
/// <item>Finishing: restore the chosen replicas and refresh interval, refresh, wait until the target is as
/// healthy as the live index, move the alias in one request, delete the old index, and finish as done.</item>
/// </list>
/// An error ends it as failed and a cancel as cancelled; either deletes the target and leaves the alias alone.
/// When the process stops mid-way, the rebuild is left for the next claimer.
/// </summary>
public sealed partial class SearchIndexRebuildRunner
{
  /// <summary>How many bundles one read takes.</summary>
  public const int BundlesPerRead = 500;

  /// <summary>
  /// The most sheets one write takes (and locks: each sheet and bundle is a PostgreSQL advisory lock, and the
  /// shared lock table holds about 6,400 by default). A bundle is never split, so a bigger bundle is one chunk.
  /// </summary>
  public const int SheetsPerChunk = 500;

  /// <summary>The refresh interval while copying: none, which makes bulk writes fastest.</summary>
  public const string NoRefresh = "-1";

  /// <summary>How long a Worker's hold on a rebuild lasts without being renewed.</summary>
  public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

  /// <summary>How long finishing waits for the target to become as healthy as the live index.</summary>
  public static readonly TimeSpan HealthWait = TimeSpan.FromSeconds(60);

  /// <summary>How many seconds ahead the runner looks for an index name no index has.</summary>
  public const int MaxNameTries = 60;

  private readonly ISearchIndexRebuildRepository _rebuilds;
  private readonly ISearchRebuildSource _source;
  private readonly ISheetRepository _sheets;
  private readonly IBundleRepository _bundles;
  private readonly SheetIndexEntryBuilder _entryBuilder;
  private readonly ISearchService _search;
  private readonly ISearchIndexAdmin _admin;
  private readonly IIndexWriteLock _writeLock;
  private readonly CurrentWork _work;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<SearchIndexRebuildRunner> _logger;

  /// <summary>Creates the runner.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchIndexRebuildRunner(
    ISearchIndexRebuildRepository rebuilds,
    ISearchRebuildSource source,
    ISheetRepository sheets,
    IBundleRepository bundles,
    SheetIndexEntryBuilder entryBuilder,
    ISearchService search,
    ISearchIndexAdmin admin,
    IIndexWriteLock writeLock,
    CurrentWork work,
    TimeProvider timeProvider,
    ILogger<SearchIndexRebuildRunner> logger)
  {
    ArgumentNullException.ThrowIfNull(rebuilds);
    ArgumentNullException.ThrowIfNull(source);
    ArgumentNullException.ThrowIfNull(sheets);
    ArgumentNullException.ThrowIfNull(bundles);
    ArgumentNullException.ThrowIfNull(entryBuilder);
    ArgumentNullException.ThrowIfNull(search);
    ArgumentNullException.ThrowIfNull(admin);
    ArgumentNullException.ThrowIfNull(writeLock);
    ArgumentNullException.ThrowIfNull(work);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);
    _rebuilds = rebuilds;
    _source = source;
    _sheets = sheets;
    _bundles = bundles;
    _entryBuilder = entryBuilder;
    _search = search;
    _admin = admin;
    _writeLock = writeLock;
    _work = work;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  /// <summary>
  /// Runs <paramref name="rebuild"/>, which <paramref name="worker"/> has just claimed, until it ends or the lease is
  /// lost. Returns its state at the end (an active state when the lease was lost).
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled; the rebuild is left as it is.</exception>
  public async Task<SearchIndexRebuildState> RunAsync(SearchIndexRebuild rebuild, string worker, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(rebuild);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    string? target = rebuild.TargetIndex;
    _work.SetActivity("Rebuilding the search index");
    try
    {
      SearchIndexRebuild current = rebuild;
      if (current.State == SearchIndexRebuildState.Finishing && target is not null && target == await _admin.GetLiveIndexAsync(ct))
      {
        // A Worker stopped after moving the alias: the rebuild is done, cancelled or not.
        await _rebuilds.FinishAsync(current.Id, worker, SearchIndexRebuildState.Done, null, ct);
        LogDone(_logger, current.Id.Value, target, null);
        return SearchIndexRebuildState.Done;
      }

      if (current.CancelRequested)
      {
        return await EndAsync(current, worker, target, SearchIndexRebuildState.Cancelled, null);
      }

      if (current.State == SearchIndexRebuildState.Requested)
      {
        (SearchIndexRebuild? started, target) = await StartAsync(current, worker, ct);
        if (started is null)
        {
          return SearchIndexRebuildState.Requested;
        }

        current = started;
      }

      // From here the target is named.
      string name = target ?? throw new InvalidOperationException("Rebuild " + current.Id.Value + " has no target index.");
      if (current.State == SearchIndexRebuildState.Building)
      {
        SearchIndexRebuild? copied = await BackfillAsync(current, worker, name, ct);
        if (copied is null)
        {
          return SearchIndexRebuildState.Building;
        }

        current = copied;

        if (current.CancelRequested)
        {
          return await EndAsync(current, worker, name, SearchIndexRebuildState.Cancelled, null);
        }

        if (!await _rebuilds.StartFinishingAsync(current.Id, worker, ct))
        {
          return SearchIndexRebuildState.Building;
        }
      }

      return await FinishAsync(current, worker, name, ct);
    }
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
      LogRebuildFailed(_logger, ex, rebuild.Id.Value);
      return await EndAsync(rebuild, worker, target, SearchIndexRebuildState.Failed, ex.Message);
    }
    finally
    {
      _work.SetActivity(null);
    }
  }

  private async Task<(SearchIndexRebuild? Rebuild, string? Target)> StartAsync(SearchIndexRebuild rebuild, string worker, CancellationToken ct)
  {
    if (rebuild.TargetIndex is { } leftover)
    {
      // A Worker stopped between naming and building: its half-made index goes.
      await _admin.DeleteIndexAsync(leftover, ct);
    }

    string target = await FreeNameAsync(ct);
    if (!await _rebuilds.SetTargetAsync(rebuild.Id, worker, target, ct))
    {
      return (null, null);
    }

    await _admin.CreateIndexAsync(target, rebuild.Shards, 0, NoRefresh, ct);
    long total = await _source.CountSheetsAsync(ct);
    if (!await _rebuilds.StartBuildingAsync(rebuild.Id, worker, total, ct))
    {
      return (null, target);
    }

    LogBuilding(_logger, rebuild.Id.Value, target, total);
    return (await _rebuilds.RenewAsync(rebuild.Id, worker, Lease, ct), target);
  }

  // The first concrete name from now on that no index has: names are to the second, so one made in the same
  // second (the first index, or a cancelled rebuild's) would otherwise be taken.
  private async Task<string> FreeNameAsync(CancellationToken ct)
  {
    DateTimeOffset now = _timeProvider.GetUtcNow();
    for (int second = 0; second < MaxNameTries; second++)
    {
      string name = SearchIndexNames.Concrete(_admin.AliasName, now.AddSeconds(second));
      if (!await _admin.IndexExistsAsync(name, ct))
      {
        return name;
      }
    }

    throw new InvalidOperationException("Every index name for the next " + MaxNameTries + " seconds is taken. Delete the leftover indexes of " + _admin.AliasName + ".");
  }

  // Copies every bundle after LastKey. Returns the row as saved last (to see a cancel), or null when the lease is lost.
  private async Task<SearchIndexRebuild?> BackfillAsync(SearchIndexRebuild rebuild, string worker, string target, CancellationToken ct)
  {
    SearchIndexRebuild current = rebuild;
    long done = rebuild.Done;
    Identity? lastKey = rebuild.LastKey;
    while (true)
    {
      IReadOnlyList<Identity> bundleIds = await _source.NextBundleIdsAsync(lastKey, BundlesPerRead, ct);
      if (bundleIds.Count == 0)
      {
        return current;
      }

      IReadOnlyList<SheetDocumentKey> keys = await _sheets.GetKeysInBundlesAsync(bundleIds, ct);
      foreach (IReadOnlyList<Identity> chunk in Chunk(bundleIds, keys))
      {
        done += await CopyAsync(chunk, keys, target, ct);
        lastKey = chunk[^1];
        SearchIndexRebuild? saved = await _rebuilds.SaveProgressAsync(current.Id, worker, done, lastKey, Lease, ct);
        if (saved is null)
        {
          LogLeaseLost(_logger, current.Id.Value);
          return null;
        }

        current = saved;
        if (current.CancelRequested)
        {
          return current;
        }
      }
    }
  }

  /// <summary>
  /// Splits bundles (in order) into runs holding at most <see cref="SheetsPerChunk"/> sheets; a bundle with
  /// more is a run of its own.
  /// </summary>
  public static IReadOnlyList<IReadOnlyList<Identity>> Chunk(IReadOnlyList<Identity> bundleIds, IReadOnlyCollection<SheetDocumentKey> keys)
  {
    ArgumentNullException.ThrowIfNull(bundleIds);
    ArgumentNullException.ThrowIfNull(keys);
    Dictionary<Identity, int> sheetsPerBundle = keys.GroupBy(k => k.BundleId).ToDictionary(g => g.Key, g => g.Count());
    List<IReadOnlyList<Identity>> chunks = [];
    List<Identity> currentChunk = [];
    int sheets = 0;
    foreach (Identity bundleId in bundleIds)
    {
      int count = sheetsPerBundle.GetValueOrDefault(bundleId);
      if (currentChunk.Count > 0 && sheets + count > SheetsPerChunk)
      {
        chunks.Add(currentChunk);
        currentChunk = [];
        sheets = 0;
      }

      currentChunk.Add(bundleId);
      sheets += count;
    }

    if (currentChunk.Count > 0)
    {
      chunks.Add(currentChunk);
    }

    return chunks;
  }

  // Writes the chunk's bundles' current sheets and entries to the target under the indexer's locks. Returns the sheets written.
  private async Task<int> CopyAsync(IReadOnlyList<Identity> bundleIds, IReadOnlyList<SheetDocumentKey> keys, string target, CancellationToken ct)
  {
    HashSet<Identity> inChunk = bundleIds.ToHashSet();
    List<Identity> sheetIds = keys.Where(k => inChunk.Contains(k.BundleId)).Select(k => k.SheetId).Distinct().ToList();
    await using (await _writeLock.AcquireAsync([.. sheetIds, .. bundleIds], ct))
    {
      // Read under the locks: a change committed after this reaches the target through the indexer. Which sheets the
      // bundles have is read again too: an entry is written whole, so a sheet that joined since would be missing from it.
      List<Identity> currentIds = (await _sheets.GetKeysInBundlesAsync(bundleIds, ct)).Select(k => k.SheetId).Distinct().ToList();
      List<Sheet> sheets = currentIds.Count == 0
        ? []
        : (await _sheets.GetByIdsAsync(currentIds, ct)).Where(s => inChunk.Contains(s.BundleId)).ToList();
      Dictionary<Identity, Bundle> bundles = (await _bundles.GetByIdsAsync(bundleIds, ct)).ToDictionary(b => b.Id);
      SheetIndexEntries built = await _entryBuilder.BuildAsync(sheets, bundles, ct);
      if (built.Problems.Count > 0)
      {
        // The indexer fails these too; they show up as its dead letters, not as a failed rebuild.
        LogSkipped(_logger, built.Problems.Count, built.Problems.First().Value);
      }

      if (built.Entries.Count > 0)
      {
        SearchIndexBatch batch = new([.. built.Entries.Values], [], []) { Bundles = BundleIndexEntry.FromSheets(built.Entries.Values) };
        await _search.UpdateAsync(batch, IndexTargets.Only(target), ct);
      }

      return built.Entries.Count;
    }
  }

  private async Task<SearchIndexRebuildState> FinishAsync(SearchIndexRebuild rebuild, string worker, string target, CancellationToken ct)
  {
    await _admin.UpdateSettingsAsync(target, rebuild.Replicas, rebuild.RefreshInterval, ct);
    await _admin.RefreshAsync(target, ct);

    string? live = await _admin.GetLiveIndexAsync(ct);
    IndexHealth wanted = live is null || live == target ? IndexHealth.Yellow : await _admin.GetHealthAsync(live, ct) ?? IndexHealth.Yellow;
    IndexHealth reached = await _admin.WaitForHealthAsync(target, wanted, HealthWait, ct);
    if (reached > wanted)
    {
      throw new InvalidOperationException(
        "The new index stayed " + reached.ToString().ToLowerInvariant() + " (the live index is " + wanted.ToString().ToLowerInvariant() + "). Check the cluster's shards.");
    }

    SearchIndexRebuild? current = await _rebuilds.RenewAsync(rebuild.Id, worker, Lease, ct);
    if (current is null)
    {
      LogLeaseLost(_logger, rebuild.Id.Value);
      return SearchIndexRebuildState.Finishing;
    }

    if (current.CancelRequested)
    {
      return await EndAsync(current, worker, target, SearchIndexRebuildState.Cancelled, null);
    }

    await _admin.MoveAliasAsync(live, target, ct);
    if (live is not null && live != target)
    {
      await _admin.DeleteIndexAsync(live, ct);
    }

    await _rebuilds.FinishAsync(rebuild.Id, worker, SearchIndexRebuildState.Done, null, ct);
    LogDone(_logger, rebuild.Id.Value, target, live);
    return SearchIndexRebuildState.Done;
  }

  // Ends a failed or cancelled rebuild: its target goes, the alias stays. Runs even when the Worker is stopping.
  private async Task<SearchIndexRebuildState> EndAsync(SearchIndexRebuild rebuild, string worker, string? target, SearchIndexRebuildState outcome, string? errorMessage)
  {
    if (target is not null)
    {
      try
      {
        // Never the live index: a Worker that stopped after moving the alias leaves the target live.
        if (target != await _admin.GetLiveIndexAsync(CancellationToken.None))
        {
          await _admin.DeleteIndexAsync(target, CancellationToken.None);
        }
      }
      catch (HttpRequestException ex)
      {
        LogTargetNotDeleted(_logger, ex, target);
      }
    }

    await _rebuilds.FinishAsync(rebuild.Id, worker, outcome, errorMessage, CancellationToken.None);
    LogEnded(_logger, rebuild.Id.Value, outcome);
    return outcome;
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Search index rebuild {Id} builds {Target}: {Total} sheets to copy")]
  private static partial void LogBuilding(ILogger logger, Guid id, string target, long total);

  [LoggerMessage(Level = LogLevel.Information, Message = "Search index rebuild {Id} is done: the alias points at {Target} (was {Old})")]
  private static partial void LogDone(ILogger logger, Guid id, string target, string? old);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Search index rebuild {Id} ended as {Outcome}; its new index was deleted")]
  private static partial void LogEnded(ILogger logger, Guid id, SearchIndexRebuildState outcome);

  [LoggerMessage(Level = LogLevel.Error, Message = "Search index rebuild {Id} failed")]
  private static partial void LogRebuildFailed(ILogger logger, Exception exception, Guid id);

  [LoggerMessage(Level = LogLevel.Warning, Message = "This Worker lost its hold on search index rebuild {Id}; another Worker resumes it")]
  private static partial void LogLeaseLost(ILogger logger, Guid id);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The rebuild skipped {Count} sheets it couldn't build, e.g.: {Example}")]
  private static partial void LogSkipped(ILogger logger, int count, string example);

  [LoggerMessage(Level = LogLevel.Error, Message = "Couldn't delete the rebuild's index {Target}; delete it by hand")]
  private static partial void LogTargetNotDeleted(ILogger logger, Exception exception, string target);
}