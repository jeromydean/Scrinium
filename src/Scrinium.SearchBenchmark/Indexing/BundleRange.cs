namespace Scrinium.SearchBenchmark.Indexing;

/// <summary>Consecutive bundles sent to the engine in one request.</summary>
/// <param name="Start">The first bundle's index.</param>
/// <param name="Count">How many bundles.</param>
/// <param name="Sheets">How many sheets they hold together.</param>
public sealed record BundleRange(int Start, int Count, long Sheets);