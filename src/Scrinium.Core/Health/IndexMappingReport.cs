namespace Scrinium.Core.Health;

/// <summary>
/// Reads what the Workers last reported about the live search index's mapping (ADMIN-1): the index-mapping check
/// of the most recent heartbeat of a Worker that hasn't stopped. The API learns from it that the index needs a rebuild.
/// </summary>
public static class IndexMappingReport
{
  /// <summary>The newest running Worker's index-mapping check, or <c>null</c> when no running Worker reported one.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="heartbeats"/> is null.</exception>
  public static CheckedDependency? Latest(IEnumerable<ServiceHeartbeat> heartbeats)
  {
    ArgumentNullException.ThrowIfNull(heartbeats);
    return heartbeats
      .Where(h => h.Service == ServiceKind.Worker && h.StoppedAt is null)
      .OrderByDescending(h => h.LastSeenAt)
      .Select(h => h.ReadChecks().FirstOrDefault(c => c.Name == DependencyCheckNames.IndexMapping))
      .FirstOrDefault(c => c is not null);
  }

  /// <summary><c>true</c> when the newest running Worker says the mapping is out of date.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="heartbeats"/> is null.</exception>
  public static bool NeedsRebuild(IEnumerable<ServiceHeartbeat> heartbeats) => Latest(heartbeats)?.Status == CheckStatus.Unhealthy;
}