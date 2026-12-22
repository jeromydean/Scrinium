namespace Scrinium.SearchBenchmark.Queries;

/// <summary>The variations of the production request that SEARCH-17 and SEARCH-22 compare.</summary>
public enum RequestShape
{
  /// <summary>The request before SEARCH-17 and SEARCH-22: no matching pages, sheets not counted (<c>track_total_hits: false</c>).</summary>
  Before,

  /// <summary>With the collapse's <c>inner_hits</c> listing each bundle's first matching pages (SEARCH-17), sheets not counted.</summary>
  MatchingPages,

  /// <summary>With every matching sheet counted (<c>track_total_hits: true</c>, SEARCH-22), no matching pages.</summary>
  ExactSheetCount,

  /// <summary>What <c>OpenSearchSearchService</c> sends now: matching pages and its sheet count.</summary>
  Production,
}