using Scrinium.Core.Health;

namespace Scrinium.Infrastructure.Health;

/// <summary>Timings of the health checks and heartbeats (ADMIN-1). Bound from the <c>Health</c> configuration section.</summary>
public sealed class HealthOptions
{
  /// <summary>The configuration section these options are bound from.</summary>
  public const string SectionName = "Health";

  /// <summary>How often each process writes its heartbeat.</summary>
  public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(30);

  /// <summary>How long a heartbeat the database hasn't seen is kept before the Worker deletes it.</summary>
  public TimeSpan HeartbeatRetention { get; set; } = TimeSpan.FromDays(1);

  /// <summary>A check that takes longer than this is degraded.</summary>
  public TimeSpan SlowCheck { get; set; } = TimeSpan.FromSeconds(1);

  /// <summary>A check that takes longer than this is unhealthy ("No answer within 5 s").</summary>
  public TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(5);

  /// <summary>When the health page reports a problem (<c>Health:Thresholds</c>).</summary>
  public HealthThresholds Thresholds { get; set; } = new();
}