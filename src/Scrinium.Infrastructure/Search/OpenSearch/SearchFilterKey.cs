namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Which facet a search filter clause belongs to (POC-6): the facets request leaves a facet's own clause out of its counts.
/// </summary>
internal enum SearchFilterKey
{
  /// <summary>A filter that isn't a facet (document numbers, file name, words of the author, created dates, file metadata); it applies to every facet.</summary>
  Other,

  /// <summary>Document type and "No type".</summary>
  DocumentType,

  /// <summary>Content type.</summary>
  FileType,

  /// <summary>Tags of which any may match, and "No tags" (not the routed tags).</summary>
  Tags,

  /// <summary>Tags that must all be there (SEARCH-23). Their own facet keeps them: a tag's count is how many documents have it as well.</summary>
  RequiredTags,

  /// <summary>Values left out (SEARCH-23); they narrow every facet, their own too.</summary>
  Excluded,

  /// <summary>Uploader.</summary>
  UploadedBy,

  /// <summary>Exact author names.</summary>
  Author,

  /// <summary>The Uploaded day range (the histogram's own filter).</summary>
  Uploaded,

  /// <summary>Status, status categories and "No status" (WORK-1).</summary>
  Status,

  /// <summary>Assignees and "Unassigned" (WORK-1).</summary>
  AssignedTo,

  /// <summary>The document date (WORK-1).</summary>
  DocumentDate,

  /// <summary>The due date (WORK-1).</summary>
  Due,

  /// <summary>The expiry date (WORK-1).</summary>
  Expires,

  /// <summary>"Routed to me".</summary>
  RoutedToMe,
}