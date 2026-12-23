namespace Scrinium.Client.Api;

/// <summary>An Access tag as an Access administrator sees it (<c>/api/admin/access-tags</c>, POC-5b).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its palette colour name.</param>
/// <param name="Description">What it is for, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
/// <param name="Grants">Its grants.</param>
/// <param name="AddedBy">The groups that may add it without Manage; empty means only people with Manage.</param>
/// <param name="RemovedBy">The groups that may remove it without Manage; empty means only people with Manage.</param>
/// <param name="Documents">How many documents carry it.</param>
/// <param name="PendingDocuments">How many of them the background re-apply hasn't brought in line yet.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="CreatedBy">The creator's display name, or <c>null</c>.</param>
public sealed record AdminAccessTag(
  Guid Id,
  string Name,
  string Color,
  string? Description,
  bool Archived,
  IReadOnlyList<AccessTagGrant> Grants,
  IReadOnlyList<GroupRef> AddedBy,
  IReadOnlyList<GroupRef> RemovedBy,
  int Documents,
  int PendingDocuments,
  DateTimeOffset CreatedAt,
  string? CreatedBy);
