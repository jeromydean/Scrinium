using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>One dependency check in <c>GET /api/admin/health</c> (ADMIN-1).</summary>
/// <param name="Name">The check's name, e.g. <c>PostgreSQL</c>.</param>
/// <param name="Status"><c>healthy</c>, <c>degraded</c> or <c>unhealthy</c>.</param>
/// <param name="DurationMs">How long it took, in milliseconds.</param>
/// <param name="Description">One plain sentence for an admin.</param>
/// <param name="Data">Small numbers by name.</param>
public sealed record DependencyCheckResponse(string Name, string Status, long DurationMs, string Description, IReadOnlyDictionary<string, long> Data)
{
  /// <summary>Maps a check.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="check"/> is null.</exception>
  public static DependencyCheckResponse From(CheckedDependency check)
  {
    ArgumentNullException.ThrowIfNull(check);
    return new DependencyCheckResponse(
      check.Name,
      HealthNames.Of(check.Status),
      (long)check.Duration.TotalMilliseconds,
      check.Description,
      check.Data);
  }
}