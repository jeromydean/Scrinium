namespace Scrinium.Core.Health;

/// <summary>The processing queue as admins see it (ADMIN-1). No file names.</summary>
/// <param name="Stages">The jobs per stage that runs, in stage order.</param>
/// <param name="OldestWaitingSince">When the job that waited longest became due (UTC), or <c>null</c>.</param>
/// <param name="RunningByInstance">Jobs held per processing worker.</param>
/// <param name="Stuck">Stuck jobs, longest stuck first.</param>
/// <param name="Failures">Failed uploads of the last <see cref="FailureWindow"/> by stage and reason.</param>
/// <param name="UploadsLastHour">Uploads that arrived in the last hour.</param>
/// <param name="FailedLastHour">Of those, the ones that failed.</param>
/// <param name="FirstFailureLastHour">The first failure among them (UTC), or <c>null</c>.</param>
public sealed record ProcessingBacklog(
  IReadOnlyList<StageBacklog> Stages,
  DateTime? OldestWaitingSince,
  IReadOnlyList<InstanceJobs> RunningByInstance,
  IReadOnlyList<StuckJob> Stuck,
  IReadOnlyList<FailureGroup> Failures,
  int UploadsLastHour,
  int FailedLastHour,
  DateTime? FirstFailureLastHour)
{
  /// <summary>How far back failures are grouped.</summary>
  public static readonly TimeSpan FailureWindow = TimeSpan.FromDays(7);

  /// <summary>An empty queue.</summary>
  public static ProcessingBacklog Empty { get; } = new([], null, [], [], [], 0, 0, null);

  /// <summary>Jobs waiting at every stage.</summary>
  public int Waiting => Stages.Sum(s => s.Waiting);

  /// <summary>Jobs running at every stage.</summary>
  public int Running => Stages.Sum(s => s.Running);

  /// <summary>Jobs backing off at every stage.</summary>
  public int BackingOff => Stages.Sum(s => s.BackingOff);
}