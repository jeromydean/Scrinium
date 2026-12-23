namespace Scrinium.Core.Health;

/// <summary>Everything the health page knows at one moment (ADMIN-1).</summary>
/// <param name="CheckedAt">When the snapshot was taken (UTC, the API's clock).</param>
/// <param name="DatabaseNow">The database's time then (UTC), the clock heartbeats are seen by.</param>
/// <param name="ApiChecks">The API's own dependency checks, run live (or from the last 10 s).</param>
/// <param name="Instances">Every process's last heartbeat.</param>
public sealed record HealthSnapshot(
  DateTime CheckedAt,
  DateTime DatabaseNow,
  IReadOnlyList<CheckedDependency> ApiChecks,
  IReadOnlyList<InstanceHealth> Instances)
{
  /// <summary>Each outbox consumer's queue.</summary>
  public IReadOnlyList<OutboxConsumerStatus> Outbox { get; init; } = [];

  /// <summary>The dead outbox deliveries by reason.</summary>
  public IReadOnlyList<DeadLetterGroup> DeadLetterGroups { get; init; } = [];

  /// <summary>The processing queue.</summary>
  public ProcessingBacklog Processing { get; init; } = ProcessingBacklog.Empty;

  /// <summary>The search index and cluster, or <c>null</c> when OpenSearch couldn't be read at all.</summary>
  public SearchHealth? Search { get; init; }

  /// <summary>The database's size, or <c>null</c> when it can't be read (not PostgreSQL).</summary>
  public DatabaseSize? Database { get; init; }

  /// <summary>The latest migration applied to the database, or <c>null</c> when unknown.</summary>
  public string? LatestAppliedMigration { get; init; }

  /// <summary>The instances whose state is <see cref="InstanceState.Live"/>.</summary>
  public IEnumerable<InstanceHealth> LiveInstances => Instances.Where(i => i.State == InstanceState.Live);
}