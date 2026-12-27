using Scrinium.Client.Api.Health;

namespace Scrinium.Client.Health;

/// <summary>One process on the System status page's Services list (ADMIN-1).</summary>
public sealed record ServiceRowItem
{
  /// <summary>Builds the row of <paramref name="instance"/>.</summary>
  /// <param name="instance">The instance.</param>
  /// <param name="usualVersion">The version most running instances have, or <c>null</c>.</param>
  /// <param name="appliedMigration">The database's latest applied migration, or <c>null</c> when unknown.</param>
  /// <param name="now">The current time.</param>
  /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
  public ServiceRowItem(ServiceInstance instance, string? usualVersion, string? appliedMigration, DateTimeOffset now)
  {
    ArgumentNullException.ThrowIfNull(instance);
    Instance = instance;
    Checks = instance.Checks.Select(c => new CheckChipItem(c)).ToList();
    StartedText = "started " + HealthText.Ago(instance.StartedAt, now);
    LastSeenText = "seen " + HealthText.Ago(instance.LastSeenAt, now);
    HasVersionDrift = IsLive && usualVersion is not null && instance.Version != usualVersion;
    HasMigrationDrift = IsLive && appliedMigration is not null && instance.MigrationId is not null && instance.MigrationId != appliedMigration;
  }

  /// <summary>The instance.</summary>
  public ServiceInstance Instance { get; }

  /// <summary>"API", "Worker" or "Processing worker".</summary>
  public string ServiceName => HealthText.Service(Instance.Service);

  /// <summary>"Running", "Not answering" or "Stopped".</summary>
  public string StateText => HealthText.State(Instance.State);

  /// <summary><c>true</c> while it writes heartbeats.</summary>
  public bool IsLive => Instance.State == "live";

  /// <summary><c>true</c> when it stopped writing heartbeats without stopping cleanly.</summary>
  public bool IsSilent => Instance.State == "silent";

  /// <summary><c>true</c> when it stopped cleanly.</summary>
  public bool IsStopped => Instance.State == "stopped";

  /// <summary><c>true</c> when an admin may remove it from the list (ADMIN-7): it isn't running.</summary>
  public bool CanRemove => IsSilent || IsStopped;

  /// <summary>"started 2 h ago".</summary>
  public string StartedText { get; }

  /// <summary>"seen 5 s ago".</summary>
  public string LastSeenText { get; }

  /// <summary><c>true</c> when it runs another version than most instances.</summary>
  public bool HasVersionDrift { get; }

  /// <summary><c>true</c> when its build expects another database migration than the one applied.</summary>
  public bool HasMigrationDrift { get; }

  /// <summary><c>true</c> when either drift is marked.</summary>
  public bool HasDrift => HasVersionDrift || HasMigrationDrift;

  /// <summary>What the drift is, or <c>null</c>.</summary>
  public string? DriftText => (HasVersionDrift, HasMigrationDrift) switch
  {
    (true, true) => "Another version and database migration than the rest",
    (true, false) => "Another version than the rest",
    (false, true) => "Expects another database migration",
    _ => null,
  };

  /// <summary>What it is busy with, or <c>null</c>.</summary>
  public string? CurrentWork => Instance.CurrentWork;

  /// <summary><c>true</c> when <see cref="CurrentWork"/> is set.</summary>
  public bool HasCurrentWork => !string.IsNullOrEmpty(CurrentWork);

  /// <summary>Its checks as chips.</summary>
  public IReadOnlyList<CheckChipItem> Checks { get; }

  /// <summary>The version most live instances run, or <c>null</c> without live instances.</summary>
  public static string? UsualVersion(IEnumerable<ServiceInstance> instances)
  {
    ArgumentNullException.ThrowIfNull(instances);
    return instances
      .Where(i => i.State == "live")
      .GroupBy(i => i.Version, StringComparer.Ordinal)
      .OrderByDescending(g => g.Count())
      .ThenBy(g => g.Key, StringComparer.Ordinal)
      .Select(g => g.Key)
      .FirstOrDefault();
  }
}