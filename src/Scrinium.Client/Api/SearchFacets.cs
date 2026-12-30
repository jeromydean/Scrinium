namespace Scrinium.Client.Api;

/// <summary>
/// The answer of <c>GET /api/search/facets</c> (POC-6): how many documents each filter option would match, each facet
/// counted with every filter except its own. Tag and type names aren't repeated: the client has the lists.
/// </summary>
/// <param name="DocumentTypes">Every document type with matches, and "No type" (<c>Id</c> null) last.</param>
/// <param name="FileTypes">Every content type with matches.</param>
/// <param name="Tags">The most used tags, then the selected tags beyond them.</param>
/// <param name="UploadedBy">The most frequent uploaders, then the selected ones and the caller beyond them.</param>
/// <param name="RoutedToMe">The "Routed to me" count, or <c>null</c> when the caller has no routed tags.</param>
/// <param name="Uploaded">The uploads histogram.</param>
/// <param name="TookMs">How long the index took, in milliseconds.</param>
/// <param name="FileTypeGroups">Every file type group with matches (UI-46), each document counted once per group.</param>
/// <param name="Authors">The most frequent authors, then the selected ones beyond them (UI-46).</param>
/// <param name="Statuses">Every status with matches, and "No status" (<c>Id</c> null) (WORK-1).</param>
/// <param name="StatusCategories">The four status categories (WORK-1).</param>
/// <param name="AssignedTo">The most frequent assignees, the caller, their groups, the selected ones and "Unassigned" (WORK-1).</param>
/// <param name="DocumentDate">The document date's named choices (WORK-1).</param>
/// <param name="Due">The due date's named choices (WORK-1).</param>
/// <param name="Expires">The expiry date's named choices (WORK-1).</param>
public sealed record SearchFacets(
  IReadOnlyList<FacetDocumentType> DocumentTypes,
  IReadOnlyList<FacetFileType> FileTypes,
  IReadOnlyList<FacetTag> Tags,
  IReadOnlyList<FacetUploader> UploadedBy,
  long? RoutedToMe,
  FacetHistogram Uploaded,
  long TookMs,
  IReadOnlyList<FacetFileTypeGroup>? FileTypeGroups = null,
  IReadOnlyList<FacetAuthor>? Authors = null,
  IReadOnlyList<FacetStatus>? Statuses = null,
  IReadOnlyList<FacetStatusCategory>? StatusCategories = null,
  IReadOnlyList<FacetAssignee>? AssignedTo = null,
  IReadOnlyList<FacetDayChoice>? DocumentDate = null,
  IReadOnlyList<FacetDayChoice>? Due = null,
  IReadOnlyList<FacetDayChoice>? Expires = null)
{
  /// <summary>The documents without tags of any kind (SEARCH-23), counted without the picked tags.</summary>
  public long Untagged { get; init; }
}