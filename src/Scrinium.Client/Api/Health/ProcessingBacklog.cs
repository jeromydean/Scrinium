namespace Scrinium.Client.Api.Health;

/// <summary>The processing queue (ADMIN-1).</summary>
/// <param name="Stages">The jobs per stage, in stage order.</param>
/// <param name="Waiting">Jobs waiting.</param>
/// <param name="Running">Jobs running.</param>
/// <param name="BackingOff">Jobs backing off.</param>
/// <param name="OldestWaitingSince">When the longest-waiting job became due (UTC), or <c>null</c>.</param>
/// <param name="RunningByInstance">Jobs held per processing worker.</param>
/// <param name="Stuck">Stuck jobs, longest stuck first.</param>
/// <param name="Failures">Failed uploads of the last 7 days by stage and reason.</param>
/// <param name="UploadsLastHour">Uploads in the last hour.</param>
/// <param name="FailedLastHour">Of those, failed.</param>
public sealed record ProcessingBacklog(
  IReadOnlyList<StageBacklog> Stages,
  int Waiting,
  int Running,
  int BackingOff,
  DateTime? OldestWaitingSince,
  IReadOnlyList<InstanceJobs> RunningByInstance,
  IReadOnlyList<StuckJob> Stuck,
  IReadOnlyList<FailureGroup> Failures,
  int UploadsLastHour,
  int FailedLastHour);