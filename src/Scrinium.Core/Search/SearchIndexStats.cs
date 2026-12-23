namespace Scrinium.Core.Search;

/// <summary>What one concrete search index holds (ADMIN-1).</summary>
/// <param name="Sheets">Sheet documents.</param>
/// <param name="Bundles">Distinct bundles among them (approximate above 40,000).</param>
/// <param name="SizeBytes">Size on disk of its primaries and replicas.</param>
public sealed record SearchIndexStats(long Sheets, long Bundles, long SizeBytes);