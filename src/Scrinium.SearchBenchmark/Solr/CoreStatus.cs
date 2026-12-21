namespace Scrinium.SearchBenchmark.Solr;

/// <summary>A core's index facts from CoreAdmin <c>STATUS</c>.</summary>
/// <param name="NumDocs">Live documents.</param>
/// <param name="SizeInBytes">The index size on disk.</param>
/// <param name="SegmentCount">Segments in the index.</param>
public sealed record CoreStatus(long NumDocs, long SizeInBytes, int SegmentCount);