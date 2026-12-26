namespace Scrinium.SearchBenchmark.Indexing;

/// <summary>Which documents an index holds.</summary>
public enum IndexLayout
{
  /// <summary>The ACL suite's: sheets with every variant's fields, small bundle documents and container documents.</summary>
  Acl,

  /// <summary>What production indexed before SEARCH-24: sheets with the production fields only.</summary>
  SheetsOnly,

  /// <summary>SEARCH-24: the same sheets without the anchor flag, plus one entry per bundle with the text of all its pages.</summary>
  BundleEntries,
}