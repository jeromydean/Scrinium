using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>Parallel clients of distinct users of one profile, the query kinds in turn, for a fixed time.</summary>
/// <param name="Variant">The ACL variant.</param>
/// <param name="Profile">The user profile.</param>
/// <param name="Clients">How many parallel clients.</param>
/// <param name="Seconds">How long the load ran.</param>
/// <param name="Requests">Requests finished in that time.</param>
/// <param name="RoundTrip">The round-trip times.</param>
/// <param name="QTime">The engine's own times.</param>
public sealed record LoadResult(AclVariant Variant, UserProfile Profile, int Clients, double Seconds, int Requests, LatencySummary RoundTrip, LatencySummary QTime)
{
  /// <summary>Requests a second.</summary>
  public double RequestsPerSecond => Seconds > 0 ? Requests / Seconds : 0;
}