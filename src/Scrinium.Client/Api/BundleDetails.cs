namespace Scrinium.Client.Api;

/// <summary>What the inspector shows about a bundle (UI-14), as <c>GET /api/bundles/{bundleId}</c> returns it.</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="DocumentNumber">The bundle's document number (at least 1).</param>
/// <param name="FileTitle">The first file's own title, or <c>null</c>.</param>
/// <param name="DisplayTitle">The title people see: the stored title, else the file's title, else "Document 10423 · Invoice.pdf".</param>
/// <param name="CreatedAt">When the bundle was uploaded.</param>
/// <param name="CreatedBy"><see cref="CreatedByYou"/> or <c>someone_else</c>.</param>
/// <param name="PageCount">How many pages the bundle has.</param>
/// <param name="Files">The original files, in the order of their first page.</param>
/// <param name="Text">How many pages have text from each source.</param>
/// <param name="Access">The bundle's ACL entries counted by kind.</param>
/// <param name="CanManageAccess">Whether the user may see and change the ACL (Manage, or <c>access.manage-any</c>).</param>
/// <param name="Title">The title a person set (POC-5), or <c>null</c>.</param>
/// <param name="DocumentType">The document type (POC-5), or <c>null</c>.</param>
/// <param name="Tags">The tags (POC-5), by name; <c>null</c> or empty for none.</param>
/// <param name="PropertiesVersion">The version of the title and type, sent back as <c>If-Match</c> when saving them.</param>
/// <param name="PropertiesChangedAt">When the title or type last changed, or <c>null</c>.</param>
/// <param name="PropertiesChangedBy">"You", the person's name, or <c>null</c> when nobody changed them yet.</param>
/// <param name="CanEdit">Whether the user may change the title, type and tags (Write).</param>
/// <param name="CreatedById">The uploader's principal id (UI-46), or <c>null</c> when unknown.</param>
/// <param name="CreatedByName">The uploader's name (UI-46), or <c>null</c> when unknown.</param>
/// <param name="Status">The status (WORK-1), or <c>null</c>.</param>
/// <param name="AssignedTo">Whom it is assigned to (WORK-1), or <c>null</c>.</param>
/// <param name="DocumentDate">What the document is dated (WORK-1), or <c>null</c>.</param>
/// <param name="DueDate">When someone must have acted (WORK-1), or <c>null</c>.</param>
/// <param name="ExpiresDate">When it stops being valid (WORK-1), or <c>null</c>.</param>
public sealed record BundleDetails(
  Guid BundleId,
  long DocumentNumber,
  string? FileTitle,
  string DisplayTitle,
  DateTimeOffset CreatedAt,
  string CreatedBy,
  int PageCount,
  IReadOnlyList<BundleFile> Files,
  PageTextCounts Text,
  AccessSummary Access,
  bool CanManageAccess = false,
  string? Title = null,
  BundleDocumentType? DocumentType = null,
  IReadOnlyList<BundleTag>? Tags = null,
  long PropertiesVersion = 1,
  DateTimeOffset? PropertiesChangedAt = null,
  string? PropertiesChangedBy = null,
  bool CanEdit = false,
  Guid? CreatedById = null,
  string? CreatedByName = null,
  BundleStatus? Status = null,
  BundleAssignee? AssignedTo = null,
  DateOnly? DocumentDate = null,
  DateOnly? DueDate = null,
  DateOnly? ExpiresDate = null)
{
  /// <summary>The value of <see cref="CreatedBy"/> when the signed-in user uploaded the bundle.</summary>
  public const string CreatedByYou = "you";

  /// <summary><c>true</c> when the signed-in user uploaded the bundle.</summary>
  public bool IsCreatedByYou => CreatedBy == CreatedByYou;
}