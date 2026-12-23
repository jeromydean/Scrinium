namespace Scrinium.Core.Health;

/// <summary>What one dependency check found, as a process stores it in its heartbeat (ADMIN-1).</summary>
/// <param name="Name">The check's name, one of <see cref="DependencyCheckNames"/>.</param>
/// <param name="Status">How the dependency answered.</param>
/// <param name="Duration">How long the check took.</param>
/// <param name="Description">One plain sentence for an admin, e.g. "Cluster is green with 1 node".</param>
/// <param name="Data">Small numbers by name, e.g. <c>nodes</c>, or empty.</param>
public sealed record CheckedDependency(string Name, CheckStatus Status, TimeSpan Duration, string Description, IReadOnlyDictionary<string, long> Data)
{
  /// <summary>No numbers.</summary>
  public static IReadOnlyDictionary<string, long> NoData { get; } = new Dictionary<string, long>();
}