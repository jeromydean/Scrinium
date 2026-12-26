namespace Scrinium.SearchBenchmark.Engines;

/// <summary>One bundle of the second request's answer.</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="MatchingPages">How many of its pages match.</param>
/// <param name="HasSnippet">Whether its best page has a snippet.</param>
public sealed record PageHit(string BundleId, long MatchingPages, bool HasSnippet);