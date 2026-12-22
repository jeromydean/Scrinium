using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>One data point: a variant, a profile, a query kind and a scenario.</summary>
/// <param name="Variant">The ACL variant.</param>
/// <param name="Profile">The user profile.</param>
/// <param name="Kind">The query kind.</param>
/// <param name="Scenario">The scenario.</param>
/// <param name="QTime">The engine's own times.</param>
/// <param name="RoundTrip">The round-trip times.</param>
/// <param name="MeanHits">The mean hit count (bundles).</param>
public sealed record PointResult(AclVariant Variant, UserProfile Profile, QueryKind Kind, Scenario Scenario, LatencySummary QTime, LatencySummary RoundTrip, double MeanHits);