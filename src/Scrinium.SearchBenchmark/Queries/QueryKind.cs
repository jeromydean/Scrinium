namespace Scrinium.SearchBenchmark.Queries;

/// <summary>The kinds of search request measured.</summary>
public enum QueryKind
{
  /// <summary>The empty search that lists everything (<c>q=*:*</c>): the worst case for the filter.</summary>
  All,

  /// <summary>One common word (top 1% frequency).</summary>
  CommonWord,

  /// <summary>One rare word (about 1 in 10,000 sheets).</summary>
  RareWord,

  /// <summary>Two words joined with AND.</summary>
  TwoWords,

  /// <summary>
  /// The production facets request (POC-6, <see cref="Infrastructure.Search.OpenSearch.OpenSearchFacetsQuery"/>) for the
  /// empty search: no filters, the last 30 days' histogram, top 10 tags and uploaders.
  /// </summary>
  Facet,

  /// <summary>The facets request with one selected document type, one selected tag and the last 30 days uploaded.</summary>
  FacetFiltered,
}