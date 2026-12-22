namespace Scrinium.SearchBenchmark.Indexing;

/// <summary>An index's facts from <c>_stats</c> (primaries only).</summary>
/// <param name="NumDocs">Live documents.</param>
/// <param name="SizeInBytes">The index size on disk.</param>
/// <param name="SegmentCount">Segments in the index.</param>
public sealed record IndexStatus(long NumDocs, long SizeInBytes, int SegmentCount);