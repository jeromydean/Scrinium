namespace Scrinium.Core.Health;

/// <summary>The codes of the problems <see cref="HealthProblemDetector"/> reports (ADMIN-1).</summary>
public static class HealthProblemCodes
{
  /// <summary>No live Worker, or no live processing worker.</summary>
  public const string NoInstance = "no-instance";

  /// <summary>A process stopped writing heartbeats without saying it stopped.</summary>
  public const string InstanceSilent = "instance-silent";

  /// <summary>A dependency check is unhealthy.</summary>
  public const string DependencyDown = "dependency-down";

  /// <summary>A dependency check is degraded.</summary>
  public const string DependencySlow = "dependency-slow";

  /// <summary>The search index's mapping is out of date.</summary>
  public const string IndexNeedsRebuild = "index-needs-rebuild";

  /// <summary>Search index changes wait too long.</summary>
  public const string IndexBehind = "index-behind";

  /// <summary>The index's counts differ from PostgreSQL's with nothing pending.</summary>
  public const string IndexMismatch = "index-mismatch";

  /// <summary>Dead outbox deliveries.</summary>
  public const string DeadLetters = "dead-letters";

  /// <summary>The search cluster is yellow.</summary>
  public const string ClusterYellow = "cluster-yellow";

  /// <summary>The search cluster is red.</summary>
  public const string ClusterRed = "cluster-red";

  /// <summary>A search node's disk is above a watermark.</summary>
  public const string DiskWatermark = "disk-watermark";

  /// <summary>Uploads that don't move.</summary>
  public const string JobsStuck = "jobs-stuck";

  /// <summary>Many uploads failed in the last hour.</summary>
  public const string FailureSpike = "failure-spike";

  /// <summary>Live processes run different versions.</summary>
  public const string VersionDrift = "version-drift";

  /// <summary>A process was built for another database migration than the database has.</summary>
  public const string MigrationMismatch = "migration-mismatch";

  /// <summary>A process's clock is off.</summary>
  public const string ClockSkew = "clock-skew";

  /// <summary>The latest search index rebuild failed.</summary>
  public const string RebuildFailed = "rebuild-failed";
}