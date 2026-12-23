namespace Scrinium.API.Endpoints;

/// <summary>An Access tag as <c>/api/admin/access-tags</c> returns it (POC-5b).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its colour's name.</param>
/// <param name="Description">Its description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived: it can't be added, but keeps granting where it is (removing still takes back).</param>
/// <param name="Grants">Its grants, by group name.</param>
/// <param name="AddedBy">The groups that may add it without Manage; empty means only people with Manage.</param>
/// <param name="RemovedBy">The groups that may remove it without Manage; empty means only people with Manage.</param>
/// <param name="Documents">How many documents carry it, whatever the caller may see.</param>
/// <param name="PendingDocuments">How many of them the background re-apply hasn't brought in line with the current grants yet.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="CreatedBy">The creator's display name, or <c>null</c> when the principal is gone.</param>
public sealed record AdminAccessTagResponse(
  Guid Id,
  string Name,
  string Color,
  string? Description,
  bool Archived,
  IReadOnlyList<AccessTagGrantResponse> Grants,
  IReadOnlyList<GroupNameResponse> AddedBy,
  IReadOnlyList<GroupNameResponse> RemovedBy,
  int Documents,
  int PendingDocuments,
  DateTimeOffset CreatedAt,
  string? CreatedBy);
