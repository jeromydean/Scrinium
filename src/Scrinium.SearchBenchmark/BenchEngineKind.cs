namespace Scrinium.SearchBenchmark;

/// <summary>The search engine the benchmark loads and queries.</summary>
public enum BenchEngineKind
{
  /// <summary>Solr (SEARCH-7), every ACL variant.</summary>
  Solr,

  /// <summary>OpenSearch (SEARCH-12b), variant C only.</summary>
  OpenSearch,
}