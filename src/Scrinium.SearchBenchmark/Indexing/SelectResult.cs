namespace Scrinium.SearchBenchmark.Indexing;

/// <summary>What one search request returned.</summary>
/// <param name="QTimeMs">The engine's own time (<c>took</c>), in milliseconds.</param>
/// <param name="NumFound">The hit count: bundles, after the collapse.</param>
/// <param name="RoundTripMs">The time from sending the request to reading the whole response, in milliseconds.</param>
/// <param name="BundleIds">The returned documents' <c>bundle_id</c>s, in order.</param>
public sealed record SelectResult(int QTimeMs, long NumFound, double RoundTripMs, IReadOnlyList<string> BundleIds);