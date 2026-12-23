using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Health;

/// <summary>An unfinished upload that doesn't move (ADMIN-1, <see cref="StuckJobs"/>); no file name.</summary>
/// <param name="JobId">The upload's job.</param>
/// <param name="Stage">The stage it is at.</param>
/// <param name="LeaseLosses">How often a processing worker stopped answering while it held the job.</param>
/// <param name="WaitingSince">When it became due while nobody holds it (UTC), or <c>null</c> while it is held or not due.</param>
/// <param name="Attempts">Failed attempts at its stage.</param>
/// <param name="StuckSince">The earliest time the evidence shows (UTC): the wait's start or the first lease loss.</param>
public sealed record StuckJob(Identity JobId, IngestionStage Stage, int LeaseLosses, DateTime? WaitingSince, int Attempts, DateTime StuckSince);