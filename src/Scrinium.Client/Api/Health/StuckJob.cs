namespace Scrinium.Client.Api.Health;

/// <summary>A stuck upload (ADMIN-1).</summary>
/// <param name="JobId">The upload's job id.</param>
/// <param name="Stage">The stage it is at.</param>
/// <param name="LeaseLosses">How often a processing worker stopped answering while working on it.</param>
/// <param name="WaitingSince">When it became due while nobody holds it (UTC), or <c>null</c>.</param>
/// <param name="Attempts">Failed attempts at its stage.</param>
/// <param name="StuckSince">The earliest time the evidence shows (UTC).</param>
public sealed record StuckJob(
  Guid JobId,
  string Stage,
  int LeaseLosses,
  DateTime? WaitingSince,
  int Attempts,
  DateTime StuckSince);