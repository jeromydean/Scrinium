namespace Scrinium.SearchBenchmark.Engines;

/// <summary>Writes benchmark documents to a search engine's index.</summary>
public interface IBenchIndexWriter
{
  /// <summary>Adds or replaces documents, without making them searchable yet.</summary>
  Task IndexAsync(IReadOnlyCollection<Dictionary<string, object>> documents, CancellationToken ct);

  /// <summary>Makes every write so far searchable (Solr: hard commit; OpenSearch: refresh).</summary>
  Task CommitAsync(CancellationToken ct);
}