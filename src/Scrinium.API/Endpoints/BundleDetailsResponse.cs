namespace Scrinium.API.Endpoints;

/// <summary>The JSON body of <c>GET /api/bundles/{bundleId}</c> (UI-14). It never holds a subject or an access token.</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="DocumentNumber">The bundle's document number.</param>
/// <param name="FileTitle">The first file's own title from its metadata, or <c>null</c>.</param>
/// <param name="DisplayTitle">The title people see: the file's title, else "Document 10423 · Invoice.pdf".</param>
/// <param name="CreatedAt">When the bundle was created (its upload).</param>
/// <param name="CreatedBy"><see cref="PersonRelation.You"/> or <see cref="PersonRelation.SomeoneElse"/>, from the caller's point of view.</param>
/// <param name="PageCount">How many pages the bundle has.</param>
/// <param name="Files">The original files, in the order of their first page.</param>
/// <param name="Text">How many pages have text from each source.</param>
/// <param name="Access">The bundle's ACL entries counted by kind.</param>
/// <param name="CanManageAccess">Whether the caller may see and change the ACL (Manage on the bundle or <c>access.manage-any</c>).</param>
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
  bool CanManageAccess);