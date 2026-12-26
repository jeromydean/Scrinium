using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// What the inspector shows about a bundle (UI-14). It holds no access token values: only
/// <see cref="Access"/>'s counts by kind.
/// </summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="DocumentNumber">The bundle's document number.</param>
/// <param name="FileTitle">The first file's own title from its metadata, or <c>null</c>.</param>
/// <param name="DisplayTitle">The title people see (see <see cref="BundleTitle.Display"/>).</param>
/// <param name="CreatedAt">When the bundle was created.</param>
/// <param name="CreatedBy">The principal who created it.</param>
/// <param name="PageCount">How many sheets the bundle has.</param>
/// <param name="Files">The bundle's original files, in the order of their first page.</param>
/// <param name="Text">How many pages have text from each source.</param>
/// <param name="Access">The bundle's ACL entries counted by kind.</param>
/// <param name="CallerCanManage">Whether the caller holds Manage on the bundle.</param>
/// <param name="Title">The title a person set (POC-5), or <c>null</c>.</param>
/// <param name="DocumentTypeId">The document type (POC-5), or <c>null</c>.</param>
/// <param name="TagIds">The bundle's tags (POC-5); <c>null</c> means none.</param>
/// <param name="PropertiesVersion">The properties version (POC-5).</param>
/// <param name="PropertiesChangedAt">When the title or type last changed, or <c>null</c>.</param>
/// <param name="PropertiesChangedBy">Who last changed them, or <c>null</c>; never sent as an id.</param>
/// <param name="CallerLevel">The caller's level on the bundle, or <c>null</c>.</param>
public sealed record BundleDetails(
  Identity BundleId,
  long DocumentNumber,
  string? FileTitle,
  string DisplayTitle,
  DateTimeOffset CreatedAt,
  Identity CreatedBy,
  int PageCount,
  IReadOnlyList<BundleFile> Files,
  PageTextCounts Text,
  AccessSummary Access,
  bool CallerCanManage = false,
  string? Title = null,
  Identity? DocumentTypeId = null,
  IReadOnlyList<Identity>? TagIds = null,
  long PropertiesVersion = 1,
  DateTimeOffset? PropertiesChangedAt = null,
  Identity? PropertiesChangedBy = null,
  AccessLevel? CallerLevel = null)
{
  /// <summary>The status, assignee and dates (WORK-1), with the rest of the properties.</summary>
  public Metadata.BundleProperties? Properties { get; init; }
}