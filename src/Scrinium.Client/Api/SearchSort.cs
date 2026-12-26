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
  DocumentNumberAscending,

  /// <summary>Highest document number first.</summary>
  DocumentNumberDescending,

  /// <summary>Title A to Z, ignoring case and accents. Untitled documents sort by their file's title or name.</summary>
  TitleAscending,

  /// <summary>Title Z to A, ignoring case and accents.</summary>
  TitleDescending,

  /// <summary>File author A to Z, ignoring case and accents; documents without an author last.</summary>
  AuthorAscending,

  /// <summary>File author Z to A, ignoring case and accents; documents without an author last.</summary>
  AuthorDescending,

  /// <summary>Fewest pages first.</summary>
  PagesAscending,

  /// <summary>Most pages first.</summary>
  PagesDescending,

  /// <summary>File type label ("DOCX", "PDF") A to Z; unknown types last.</summary>
  FileTypeAscending,

  /// <summary>File type label Z to A; unknown types last.</summary>
  FileTypeDescending,

  /// <summary>Earliest due date first; documents without one last (WORK-1).</summary>
  DueAscending,

  /// <summary>Latest due date first; documents without one last.</summary>
  DueDescending,

  /// <summary>Earliest document date first; documents without one last (WORK-1).</summary>
  DocumentDateAscending,

  /// <summary>Latest document date first; documents without one last.</summary>
  DocumentDateDescending,
}