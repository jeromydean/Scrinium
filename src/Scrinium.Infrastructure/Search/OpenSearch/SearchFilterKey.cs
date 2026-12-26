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

  /// <summary>Tags (not the routed tags).</summary>
  Tags,

  /// <summary>Uploader.</summary>
  UploadedBy,

  /// <summary>Exact author names.</summary>
  Author,

  /// <summary>The Uploaded day range (the histogram's own filter).</summary>
  Uploaded,

  /// <summary>"Routed to me".</summary>
  RoutedToMe,
}