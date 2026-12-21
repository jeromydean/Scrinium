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

  /// <summary>The empty search with the planned facet: <c>file_ext</c> counted by <c>unique(bundle_id)</c>, collapse excluded.</summary>
  Facet,
}