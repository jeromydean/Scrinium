namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Which facet a search filter clause belongs to (POC-6): the facets request leaves a facet's own clause out of its counts.
/// <see cref="SearchFilterKeys.IsBundleLevel"/> says whether the clause's field is the same on every sheet of a bundle.
/// </summary>
internal enum SearchFilterKey
{
  /// <summary>A filter that isn't a facet and differs between a bundle's sheets (file name, author, created dates, file metadata); it applies to every facet.</summary>
  Other,

  /// <summary>Document numbers: not a facet, applies to every facet, and the same on every sheet of a bundle.</summary>
  DocumentNumber,

  /// <summary>Document type and "No type".</summary>
  DocumentType,

  /// <summary>Content type.</summary>
  FileType,

  /// <summary>Tags (not the routed tags).</summary>
  Tags,

  /// <summary>Uploader.</summary>
  UploadedBy,

  /// <summary>The Uploaded day range (the histogram's own filter).</summary>
  Uploaded,

  /// <summary>"Routed to me".</summary>
  RoutedToMe,
}