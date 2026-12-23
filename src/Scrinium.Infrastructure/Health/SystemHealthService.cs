using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Health;

/// <summary>
/// Builds the <see cref="HealthSnapshot"/> (ADMIN-1): the API's own checks (every registered health check, from
/// <see cref="DependencyCheckCache"/> while fresh), every process's heartbeat with its state, the outbox and its dead
/// deliveries by reason, the processing queue, the search index and cluster with their disk watermarks, and the
/// database's size and latest migration. OpenSearch not answering leaves the search part partly empty instead of
/// failing the snapshot: its check reports the outage.
/// </summary>
public sealed class SystemHealthService : ISystemHealthService
{
  private readonly HealthCheckService _checks;
  private readonly DependencyCheckCache _cache;
  private readonly IHeartbeatRepository _heartbeats;
  private readonly IOutboxAdminRepository _outbox;
  private readonly IProcessingQueueReader _processing;
  private readonly IDatabaseStatsReader _database;
  private readonly ISearchIndexAdmin _searchAdmin;
  private readonly ISearchClusterReader _cluster;
  private readonly ISearchRebuildSource _source;
  private readonly ISearchIndexRebuildRepository _rebuilds;
  private readonly TimeProvider _timeProvider;
  private readonly HealthOptions _options;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public SystemHealthService(
    HealthCheckService checks,
    DependencyCheckCache cache,
    IHeartbeatRepository heartbeats,
    IOutboxAdminRepository outbox,
    IProcessingQueueReader processing,
    IDatabaseStatsReader database,
    ISearchIndexAdmin searchAdmin,
    ISearchClusterReader cluster,
    ISearchRebuildSource source,
    ISearchIndexRebuildRepository rebuilds,
    TimeProvider timeProvider,
    IOptions<HealthOptions> options)
  {
    ArgumentNullException.ThrowIfNull(checks);
    ArgumentNullException.ThrowIfNull(cache);
    ArgumentNullException.ThrowIfNull(heartbeats);
    ArgumentNullException.ThrowIfNull(outbox);
    ArgumentNullException.ThrowIfNull(processing);
    ArgumentNullException.ThrowIfNull(database);
    ArgumentNullException.ThrowIfNull(searchAdmin);
    ArgumentNullException.ThrowIfNull(cluster);
    ArgumentNullException.ThrowIfNull(source);
    ArgumentNullException.ThrowIfNull(rebuilds);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    _checks = checks;
    _cache = cache;
    _heartbeats = heartbeats;
    _outbox = outbox;
    _processing = processing;
    _database = database;
    _searchAdmin = searchAdmin;
    _cluster = cluster;
    _source = source;
    _rebuilds = rebuilds;
    _timeProvider = timeProvider;
    _options = options.Value;
  }

  /// <inheritdoc />
  public async Task<HealthSnapshot> GetSnapshotAsync(CancellationToken ct = default)
  {
    IReadOnlyList<CheckedDependency> apiChecks = await _cache.GetAsync(RunChecksAsync, ct);
    DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
    DateTime databaseNow = await _heartbeats.GetDatabaseNowAsync(ct);
    IReadOnlyList<ServiceHeartbeat> heartbeats = await _heartbeats.ListAsync(ct);
    List<InstanceHealth> instances = heartbeats
      .Select(h => new InstanceHealth(h, HeartbeatStates.Of(h, databaseNow, _options.HeartbeatInterval), h.ReadChecks()))
      .ToList();
    IReadOnlyList<OutboxConsumerStatus> outbox = await _outbox.GetConsumersAsync(OutboxSubscriptions.Default.Consumers, now.AddHours(-1), ct);
    IReadOnlyList<DeadLetterGroup> deadLetters = ErrorGroups.GroupDeadLetters(await _outbox.ListDeadLettersAsync(ct));
    return new HealthSnapshot(now, databaseNow, apiChecks, instances)
    {
      Outbox = outbox,
      DeadLetterGroups = deadLetters,
      Processing = await _processing.GetAsync(now, _options.Thresholds, ct),
      Search = await ReadSearchAsync(ct),
      Database = await _database.GetSizeAsync(ct),
      LatestAppliedMigration = await _database.GetLatestAppliedMigrationAsync(ct),
    };
  }

  /// <inheritdoc />
  public IReadOnlyList<HealthProblem> ProblemsOf(HealthSnapshot snapshot)
  {
    ArgumentNullException.ThrowIfNull(snapshot);
    return HealthProblemDetector.Detect(snapshot, _options.Thresholds, _timeProvider.GetUtcNow());
  }

  private async Task<SearchHealth> ReadSearchAsync(CancellationToken ct)
  {
    long storedSheets = await _source.CountSheetsAsync(ct);
    long storedBundles = await _source.CountBundlesAsync(ct);
    SearchIndexRebuild? active = await _rebuilds.GetActiveAsync(ct);
    IReadOnlyList<SearchIndexRebuild> recent = await _rebuilds.ListRecentAsync(1, ct);
    SearchIndexRebuild? latest = recent.Count == 0 ? null : recent[0];
    string? live = null;
    SearchIndexStats? stats = null;
    int? replicas = null;
    SearchClusterView? cluster = null;
    DiskWatermarks? watermarks = null;
    try
    {
      live = await _searchAdmin.GetLiveIndexAsync(ct);
      if (live is not null)
      {
        stats = await _cluster.GetIndexStatsAsync(live, ct);
        replicas = (await _searchAdmin.GetSettingsAsync(live, ct))?.Replicas;
      }

      cluster = await _cluster.GetClusterAsync(ct);
      watermarks = await _cluster.GetDiskWatermarksAsync(ct);
    }
    catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
    {
      // OpenSearch didn't answer (or answered nonsense): the OpenSearch check says so; keep what was read.
    }

    return new SearchHealth(live, stats, storedSheets, storedBundles, replicas, cluster, watermarks, active, latest);
  }

  private async Task<IReadOnlyList<CheckedDependency>> RunChecksAsync(CancellationToken ct) =>
    HealthReportMapper.ToChecks(await _checks.CheckHealthAsync(ct), _options);
}