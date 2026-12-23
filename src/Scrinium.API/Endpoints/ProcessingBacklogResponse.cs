using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/processing</c> (ADMIN-1). No file names.</summary>
/// <param name="Stages">The jobs per stage, in stage order.</param>
/// <param name="Waiting">Jobs waiting at every stage.</param>
/// <param name="Running">Jobs running at every stage.</param>
/// <param name="BackingOff">Jobs backing off at every stage.</param>
/// <param name="OldestWaitingSince">When the job that waited longest became due (UTC), or <c>null</c>.</param>
/// <param name="RunningByInstance">Jobs held per processing worker.</param>
/// <param name="Stuck">Stuck jobs, longest stuck first.</param>
/// <param name="Failures">Failed uploads of the last 7 days by stage and reason.</param>
/// <param name="UploadsLastHour">Uploads that arrived in the last hour.</param>
/// <param name="FailedLastHour">Of those, the ones that failed.</param>
public sealed record ProcessingBacklogResponse(
  IReadOnlyList<StageBacklogResponse> Stages,
  int Waiting,
  int Running,
  int BackingOff,
  DateTime? OldestWaitingSince,
  IReadOnlyList<InstanceJobsResponse> RunningByInstance,
  IReadOnlyList<StuckJobResponse> Stuck,
  IReadOnlyList<FailureGroupResponse> Failures,
  int UploadsLastHour,
  int FailedLastHour)
{
  /// <summary>Maps the queue.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="queue"/> is null.</exception>
  public static ProcessingBacklogResponse From(ProcessingBacklog queue)
  {
    ArgumentNullException.ThrowIfNull(queue);
    return new ProcessingBacklogResponse(
      queue.Stages.Select(StageBacklogResponse.From).ToList(),
      queue.Waiting,
      queue.Running,
      queue.BackingOff,
      queue.OldestWaitingSince,
      queue.RunningByInstance.Select(i => new InstanceJobsResponse(i.InstanceId, i.Jobs)).ToList(),
      queue.Stuck.Select(StuckJobResponse.From).ToList(),
      queue.Failures.Select(FailureGroupResponse.From).ToList(),
      queue.UploadsLastHour,
      queue.FailedLastHour);
  }
}