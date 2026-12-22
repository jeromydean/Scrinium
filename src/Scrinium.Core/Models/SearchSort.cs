namespace Scrinium.Core.Models;

/// <summary>The order of a search's bundles.</summary>
public enum SearchSort
{
  /// <summary>Best match first. A blank query has no scores to rank by and sorts newest uploaded first.</summary>
  Relevance,

  /// <summary>Most recently uploaded first.</summary>
  UploadedNewest,

  /// <summary>Least recently uploaded first.</summary>
  UploadedOldest,

  /// <summary>Lowest document number first.</summary>
  DocumentNumber,
}