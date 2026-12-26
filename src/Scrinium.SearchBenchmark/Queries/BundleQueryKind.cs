namespace Scrinium.SearchBenchmark.Queries;

/// <summary>The requests the bundles suite sends to both indexes (SEARCH-24).</summary>
public enum BundleQueryKind
{
  /// <summary>The blank search.</summary>
  Blank,

  /// <summary>One common word.</summary>
  CommonWord,

  /// <summary>One rare word.</summary>
  RareWord,

  /// <summary>Two common words of the page text, which many bundles hold on different pages.</summary>
  TwoWords,

  /// <summary>The two words of a planted pair.</summary>
  PlantedPair,

  /// <summary>A planted pair as a quoted phrase.</summary>
  PlantedPhrase,

  /// <summary>A planted pair's first word without its second (<c>first -second</c>).</summary>
  PlantedExcluded,

  /// <summary>The facets of the blank search.</summary>
  Facets,

  /// <summary>The facets with a document type, a tag and the last 30 days selected.</summary>
  FacetsFiltered,

  /// <summary>The facets of a search for two common words.</summary>
  FacetsTwoWords,
}