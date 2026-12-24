namespace Scrinium.Client.Api.Health;

/// <summary>What <c>GET /api/admin/health</c> returns (ADMIN-1): checks, instances, problems, queues, capacity and searches.</summary>
/// <param name="CheckedAt">When the API took the snapshot (UTC).</param>
/// <param name="Checks">The API's own dependency checks.</param>
/// <param name="Instances">Every process's last heartbeat.</param>
/// <param name="Problems">What is wrong, worst first.</param>
/// <param name="LatestAppliedMigration">The database's latest applied migration, or <c>null</c>.</param>
/// <param name="Outbox">Each outbox consumer's queue.</param>
/// <param name="Processing">The processing queue.</param>
/// <param name="Capacity">Disk and database size.</param>
/// <param name="Searches">The searches the answering API process counted in the last 30 minutes (ADMIN-4).</param>
public sealed record HealthReport(
  DateTime CheckedAt,
  IReadOnlyList<DependencyCheck> Checks,
  IReadOnlyList<ServiceInstance> Instances,
  IReadOnlyList<HealthProblem> Problems,
  string? LatestAppliedMigration,
  IReadOnlyList<OutboxConsumer> Outbox,
  ProcessingBacklog Processing,
  CapacityReport Capacity,
  SearchActivityReport Searches);