namespace Scrinium.API.Endpoints;

/// <summary>The JSON body of <c>GET /api/bundles/{bundleId}</c> (UI-14). It never holds an external subject or an access token.</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="DocumentNumber">The bundle's document number.</param>
/// <param name="FileTitle">The first file's own title from its metadata, or <c>null</c>.</param>
/// <param name="DisplayTitle">The title people see: the stored title, else the file's title, else "Document 10423 · Invoice.pdf".</param>
/// <param name="CreatedAt">When the bundle was created (its upload).</param>
/// <param name="CreatedBy"><see cref="PersonRelation.You"/> or <see cref="PersonRelation.SomeoneElse"/>, from the caller's point of view.</param>
/// <param name="PageCount">How many pages the bundle has.</param>
/// <param name="Files">The original files, in the order of their first page.</param>
/// <param name="Text">How many pages have text from each source.</param>
/// <param name="Access">The bundle's ACL entries counted by kind.</param>
/// <param name="CanManageAccess">Whether the caller may see and change the ACL (Manage on the bundle or <c>access.manage-any</c>).</param>
/// <param name="Title">The title a person set (POC-5), or <c>null</c>.</param>
/// <param name="DocumentType">The document type (POC-5), or <c>null</c>.</param>
/// <param name="Tags">The tags by name (POC-5), each with whether the caller may remove it.</param>
/// <param name="PropertiesVersion">The properties version (POC-5), also sent as the <c>ETag</c>.</param>
/// <param name="PropertiesChangedAt">When the title or type last changed, or <c>null</c>.</param>
/// <param name="PropertiesChangedBy">Who changed them: a display name, <c>You</c>, or <c>null</c>.</param>
/// <param name="CanEdit">Whether the caller may change the title, type and tags (Write on the bundle).</param>
/// <param name="CreatedById">The creator's principal id, the value of the search's <c>uploadedBy</c> filter (UI-46).</param>
/// <param name="CreatedByName">The creator's display name, or <c>null</c> when the principal is gone (UI-46). The search's Uploaded by filter shows the same name to the same people.</param>
public sealed record BundleDetailsResponse(
  Guid BundleId,
  long DocumentNumber,
  string? FileTitle,
  string DisplayTitle,
  DateTimeOffset CreatedAt,
  string CreatedBy,
  int PageCount,
  IReadOnlyList<BundleFileResponse> Files,
  PageTextCountsResponse Text,
  AccessSummaryResponse Access,
  bool CanManageAccess,
  string? Title = null,
  BundleDocumentTypeResponse? DocumentType = null,
  IReadOnlyList<BundleTagResponse>? Tags = null,
  long PropertiesVersion = 1,
  DateTimeOffset? PropertiesChangedAt = null,
  string? PropertiesChangedBy = null,
  bool CanEdit = false,
  Guid? CreatedById = null,
  string? CreatedByName = null)
{
  /// <summary>The status (WORK-1), or <c>null</c>.</summary>
  public BundleStatusResponse? Status { get; init; }

  /// <summary>The user or group it is assigned to (WORK-1), or <c>null</c>.</summary>
  public BundleAssigneeResponse? AssignedTo { get; init; }

  /// <summary>The day the document is dated (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DocumentDate { get; init; }

  /// <summary>The day someone must act by (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DueDate { get; init; }

  /// <summary>The last day the document is valid (WORK-1), or <c>null</c>.</summary>
  public DateOnly? ExpiresDate { get; init; }
}