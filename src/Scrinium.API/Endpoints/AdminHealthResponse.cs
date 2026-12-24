namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/health</c> (ADMIN-1).</summary>
/// <param name="CheckedAt">When the snapshot was taken (UTC).</param>
/// <param name="Checks">The API's own dependency checks, run live (or from the last 10 s).</param>
/// <param name="Instances">Every process's last heartbeat.</param>
/// <param name="Problems">What is wrong, worst first.</param>
/// <param name="LatestAppliedMigration">The database's latest applied migration, to compare with each instance's; <c>null</c> when unknown.</param>
/// <param name="Outbox">Each outbox consumer's queue (the live chart's search index backlog).</param>
/// <param name="Processing">The processing queue (the live chart's jobs waiting and running).</param>
/// <param name="Capacity">Disk and database size.</param>
/// <param name="Searches">The searches this API process answered in the last 30 minutes (ADMIN-4).</param>
public sealed record AdminHealthResponse(
  DateTime CheckedAt,
  IReadOnlyList<DependencyCheckResponse> Checks,
  IReadOnlyList<InstanceResponse> Instances,
  IReadOnlyList<HealthProblemResponse> Problems,
  string? LatestAppliedMigration,
  IReadOnlyList<OutboxConsumerResponse> Outbox,
  ProcessingBacklogResponse Processing,
  CapacityResponse Capacity,
  SearchActivityResponse Searches);