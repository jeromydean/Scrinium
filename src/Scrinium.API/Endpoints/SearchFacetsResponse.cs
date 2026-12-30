namespace Scrinium.API.Endpoints;

/// <summary>
/// The answer of <c>GET /api/search/facets</c> (POC-6): how many documents each filter option would match, each
/// facet counted with every filter except its own. Tag and type names aren't repeated: the client has the lists.
/// </summary>
/// <param name="DocumentTypes">Every document type with matches, and "No type" (<c>id</c> null) last.</param>
/// <param name="FileTypes">Every content type with matches.</param>
/// <param name="Tags">The most used tags, then the selected tags beyond them.</param>
/// <param name="UploadedBy">The most frequent uploaders, then the selected ones and the caller beyond them.</param>
/// <param name="RoutedToMe">The "Routed to me" count, or <c>null</c> when the caller has no routed tags.</param>
/// <param name="Uploaded">The uploads histogram.</param>
/// <param name="TookMs">How long the index took, in milliseconds.</param>
/// <param name="FileTypeGroups">Every file type group (UI-46), counting a document once per group.</param>
/// <param name="Authors">The most frequent authors by exact name, then the selected ones beyond them (UI-46).</param>
public sealed record SearchFacetsResponse(
  IReadOnlyList<FacetDocumentTypeResponse> DocumentTypes,
  IReadOnlyList<FacetFileTypeResponse> FileTypes,
  IReadOnlyList<FacetTagResponse> Tags,
  IReadOnlyList<FacetUploaderResponse> UploadedBy,
  long? RoutedToMe,
  UploadHistogramResponse Uploaded,
  long TookMs,
  IReadOnlyList<FacetFileTypeGroupResponse> FileTypeGroups,
  IReadOnlyList<FacetAuthorResponse> Authors)
{
  /// <summary>Every status with matches, and "No status" (<c>id</c> null) last (WORK-1).</summary>
  public IReadOnlyList<FacetStatusResponse> Statuses { get; init; } = [];

  /// <summary>The four status categories, each counting its statuses together (WORK-1).</summary>
  public IReadOnlyList<FacetStatusCategoryResponse> StatusCategories { get; init; } = [];

  /// <summary>The most frequent assignees, the selected ones, the caller, their groups with documents, and "Unassigned" (WORK-1).</summary>
  public IReadOnlyList<FacetAssigneeResponse> AssignedTo { get; init; } = [];

  /// <summary>The named document date choices (WORK-1).</summary>
  public IReadOnlyList<FacetChoiceResponse> DocumentDate { get; init; } = [];

  /// <summary>The named due date choices (WORK-1).</summary>
  public IReadOnlyList<FacetChoiceResponse> Due { get; init; } = [];

  /// <summary>The named expiry date choices (WORK-1).</summary>
  public IReadOnlyList<FacetChoiceResponse> Expires { get; init; } = [];

  /// <summary>The documents without tags of any kind (SEARCH-23), counted without the picked tags.</summary>
  public long Untagged { get; init; }
}