namespace Scrinium.Client.Api;

/// <summary>The order of the search results, as the API's <c>sort</c> parameter offers it.</summary>
public enum SearchSort
{
  /// <summary>Best match first; newest uploaded first when the search text is blank.</summary>
  Relevance,

  /// <summary>Most recently uploaded first.</summary>
  UploadedNewest,

  /// <summary>Least recently uploaded first.</summary>
  UploadedOldest,

  /// <summary>Lowest document number first.</summary>
  DocumentNumber,
}