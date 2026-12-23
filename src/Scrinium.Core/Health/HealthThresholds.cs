namespace Scrinium.Core.Health;

/// <summary>
/// When the health page reports a problem (ADMIN-1). Bound from <c>Health:Thresholds</c>; not editable in the app yet.
/// </summary>
public sealed class HealthThresholds
{
  /// <summary>A job whose lease ran out this many times is stuck.</summary>
  public int LeaseLossesStuck { get; set; } = 2;

  /// <summary>A job waiting longer than this to be picked up is stuck.</summary>
  public TimeSpan JobWaitWarning { get; set; } = TimeSpan.FromMinutes(15);

  /// <summary>A process whose clock is further than this from the database's is reported.</summary>
  public TimeSpan ClockSkew { get; set; } = TimeSpan.FromSeconds(10);

  /// <summary>A search index change waiting longer than this is a warning.</summary>
  public TimeSpan IndexBehindWarning { get; set; } = TimeSpan.FromMinutes(5);

  /// <summary>A search index change waiting longer than this is critical.</summary>
  public TimeSpan IndexBehindCritical { get; set; } = TimeSpan.FromMinutes(30);

  /// <summary>More failed uploads than this in the last hour, together with <see cref="FailureSpikeShare"/>, is a spike.</summary>
  public int FailureSpikeCount { get; set; } = 10;

  /// <summary>More than this share (0 to 1) of the last hour's uploads failed, together with <see cref="FailureSpikeCount"/>, is a spike.</summary>
  public double FailureSpikeShare { get; set; } = 0.2;
}