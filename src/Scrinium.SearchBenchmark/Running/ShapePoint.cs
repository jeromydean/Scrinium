using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>One data point of the request shape comparison: a shape, a profile and a query kind, with distinct users.</summary>
/// <param name="Shape">The request shape.</param>
/// <param name="Profile">The user profile.</param>
/// <param name="Kind">The query kind.</param>
/// <param name="QTime">The engine's own times.</param>
/// <param name="RoundTrip">The round-trip times.</param>
/// <param name="MeanHits">The mean hit count (bundles).</param>
public sealed record ShapePoint(RequestShape Shape, UserProfile Profile, QueryKind Kind, LatencySummary QTime, LatencySummary RoundTrip, double MeanHits);