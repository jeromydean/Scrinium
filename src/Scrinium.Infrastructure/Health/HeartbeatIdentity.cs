using System.Reflection;
using Scrinium.Core.Health;

namespace Scrinium.Infrastructure.Health;

/// <summary>Who this process is, for its heartbeats (ADMIN-1). Made once at start and registered as a singleton.</summary>
/// <param name="Service">Which process it is.</param>
/// <param name="InstanceId">Its id: the same value it puts on the leases it takes (<c>OutboxWorkerId</c>).</param>
/// <param name="Host">The machine it runs on.</param>
/// <param name="Version">The build's informational version.</param>
/// <param name="StartedAt">When it started (UTC).</param>
/// <param name="PrunesHeartbeats">Whether this process deletes old heartbeats (the Worker).</param>
public sealed record HeartbeatIdentity(ServiceKind Service, string InstanceId, string Host, string Version, DateTime StartedAt, bool PrunesHeartbeats)
{
  /// <summary>The informational version of <paramref name="assembly"/> (or "unknown").</summary>
  public static string VersionOf(Assembly? assembly) =>
    assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
      ?? assembly?.GetName().Version?.ToString()
      ?? "unknown";
}