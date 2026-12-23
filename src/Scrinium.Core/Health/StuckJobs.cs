namespace Scrinium.Core.Health;

/// <summary>Decides whether an unfinished upload is stuck (ADMIN-1).</summary>
public static class StuckJobs
{
  /// <summary>
  /// <c>true</c> when <paramref name="leaseLosses"/> reached <see cref="HealthThresholds.LeaseLossesStuck"/>, or the job
  /// has waited since <paramref name="waitingSince"/> for longer than <see cref="HealthThresholds.JobWaitWarning"/>.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="thresholds"/> is null.</exception>
  public static bool IsStuck(int leaseLosses, DateTime? waitingSince, HealthThresholds thresholds, DateTime now)
  {
    ArgumentNullException.ThrowIfNull(thresholds);
    return leaseLosses >= thresholds.LeaseLossesStuck || (waitingSince is { } since && now - since > thresholds.JobWaitWarning);
  }
}