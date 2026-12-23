namespace Scrinium.Core.Health;

/// <summary>
/// The last heartbeat of one process (ADMIN-1): one row per instance, written every
/// <c>Health:HeartbeatInterval</c>. <see cref="LastSeenAt"/> is the database's clock, so a process with a
/// wrong clock can't look alive; <see cref="ReportedAt"/> is the process's clock, for the clock-skew check.
/// </summary>
public sealed class ServiceHeartbeat
{
  /// <summary>The longest stored <see cref="InstanceId"/>.</summary>
  public const int MaxInstanceIdLength = 200;

  /// <summary>The longest stored <see cref="Host"/>.</summary>
  public const int MaxHostLength = 200;

  /// <summary>The longest stored <see cref="Version"/>.</summary>
  public const int MaxVersionLength = 100;

  /// <summary>The longest stored <see cref="MigrationId"/>.</summary>
  public const int MaxMigrationIdLength = 150;

  /// <summary>The longest stored <see cref="CurrentWork"/>.</summary>
  public const int MaxCurrentWorkLength = 200;

  private ServiceHeartbeat()
  {
  }

  /// <summary>The process's id (the key).</summary>
  public string InstanceId { get; private set; } = string.Empty;

  /// <summary>Which process it is.</summary>
  public ServiceKind Service { get; private set; }

  /// <summary>The machine it runs on.</summary>
  public string Host { get; private set; } = string.Empty;

  /// <summary>The build's informational version.</summary>
  public string Version { get; private set; } = string.Empty;

  /// <summary>When the process started (UTC).</summary>
  public DateTime StartedAt { get; private set; }

  /// <summary>When it wrote its last heartbeat, by its own clock (UTC).</summary>
  public DateTime ReportedAt { get; private set; }

  /// <summary>When the database received its last heartbeat, by the database's clock (UTC).</summary>
  public DateTime LastSeenAt { get; private set; }

  /// <summary>When it stopped cleanly (UTC), or <c>null</c> while it runs (or when it died without saying so).</summary>
  public DateTime? StoppedAt { get; private set; }

  /// <summary>The latest database migration the build knows, or <c>null</c>.</summary>
  public string? MigrationId { get; private set; }

  /// <summary>Its own dependency checks, as JSON (<see cref="DependencyChecksJson"/>).</summary>
  public string Checks { get; private set; } = "[]";

  /// <summary>What it was busy with, or <c>null</c> when idle.</summary>
  public string? CurrentWork { get; private set; }

  /// <summary>Creates the row of a process's first heartbeat, seen by the database at <paramref name="seenAt"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
  /// <exception cref="ArgumentException">The report's instance id is blank.</exception>
  public static ServiceHeartbeat Create(HeartbeatReport report, DateTime seenAt)
  {
    ArgumentNullException.ThrowIfNull(report);
    ArgumentException.ThrowIfNullOrWhiteSpace(report.InstanceId);
    ServiceHeartbeat heartbeat = new() { InstanceId = Cut(report.InstanceId, MaxInstanceIdLength) };
    heartbeat.Report(report, seenAt);
    return heartbeat;
  }

  /// <summary>Records a new heartbeat, seen by the database at <paramref name="seenAt"/>; a stopped row runs again.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
  public void Report(HeartbeatReport report, DateTime seenAt)
  {
    ArgumentNullException.ThrowIfNull(report);
    Service = report.Service;
    Host = Cut(report.Host, MaxHostLength);
    Version = Cut(report.Version, MaxVersionLength);
    StartedAt = AsUtc(report.StartedAt);
    ReportedAt = AsUtc(report.ReportedAt);
    LastSeenAt = AsUtc(seenAt);
    StoppedAt = null;
    MigrationId = report.MigrationId is null ? null : Cut(report.MigrationId, MaxMigrationIdLength);
    Checks = DependencyChecksJson.Write(report.Checks);
    CurrentWork = report.CurrentWork is null ? null : Cut(report.CurrentWork, MaxCurrentWorkLength);
  }

  /// <summary>Marks the process stopped cleanly at the database time <paramref name="stoppedAt"/>.</summary>
  public void MarkStopped(DateTime stoppedAt) => StoppedAt = AsUtc(stoppedAt);

  /// <summary>The checks of <see cref="Checks"/>; empty when it can't be read.</summary>
  public IReadOnlyList<CheckedDependency> ReadChecks() => DependencyChecksJson.Read(Checks);

  private static string Cut(string value, int length) => value.Length > length ? value[..length] : value;

  private static DateTime AsUtc(DateTime value) => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value.ToUniversalTime(), DateTimeKind.Utc);
}