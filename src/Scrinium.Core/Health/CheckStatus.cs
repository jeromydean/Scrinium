namespace Scrinium.Core.Health;

/// <summary>How a dependency check answered (ADMIN-1), best first. Mirrors the health checks' status in Core.</summary>
public enum CheckStatus
{
  /// <summary>It answered quickly and correctly.</summary>
  Healthy = 0,

  /// <summary>It answered, but slowly or with a warning (e.g. a yellow cluster).</summary>
  Degraded = 1,

  /// <summary>It didn't answer, answered with an error, or is broken (e.g. a red cluster).</summary>
  Unhealthy = 2,
}