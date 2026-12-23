namespace Scrinium.Client.Api.Health;

/// <summary>One dependency check (ADMIN-1).</summary>
/// <param name="Name">The check's name, e.g. <c>PostgreSQL</c>.</param>
/// <param name="Status"><c>healthy</c>, <c>degraded</c> or <c>unhealthy</c>.</param>
/// <param name="DurationMs">How long it took, in milliseconds.</param>
/// <param name="Description">One plain sentence.</param>
/// <param name="Data">Small numbers by name.</param>
public sealed record DependencyCheck(
  string Name,
  string Status,
  long DurationMs,
  string Description,
  IReadOnlyDictionary<string, long>? Data);