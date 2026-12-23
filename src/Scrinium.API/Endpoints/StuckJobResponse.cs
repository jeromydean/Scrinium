using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>An upload that doesn't move (ADMIN-1). No file name: the System administrator doesn't read content.</summary>
/// <param name="JobId">The upload's job id (as in the Processing screen).</param>
/// <param name="Stage">The stage it is at.</param>
/// <param name="LeaseLosses">How often a processing worker stopped answering while working on it.</param>
/// <param name="WaitingSince">When it became due while nobody holds it (UTC), or <c>null</c>.</param>
/// <param name="Attempts">Failed attempts at its stage.</param>
/// <param name="StuckSince">The earliest time the evidence shows (UTC).</param>
public sealed record StuckJobResponse(Guid JobId, string Stage, int LeaseLosses, DateTime? WaitingSince, int Attempts, DateTime StuckSince)
{
  /// <summary>Maps a stuck job.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="job"/> is null.</exception>
  public static StuckJobResponse From(StuckJob job)
  {
    ArgumentNullException.ThrowIfNull(job);
    return new StuckJobResponse(job.JobId.Value, HealthNames.Of(job.Stage), job.LeaseLosses, job.WaitingSince, job.Attempts, job.StuckSince);
  }
}