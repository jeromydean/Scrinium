namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>POST /api/admin/access-tags</c> (POC-5b).</summary>
/// <param name="Name">The name, 1 to 50 characters, unique across Tags and Access tags.</param>
/// <param name="Color">A palette colour's name, e.g. <c>teal</c>.</param>
/// <param name="Description">The description, up to 200 characters.</param>
/// <param name="Grants">1 to 5 grants, one per group.</param>
/// <param name="AddedBy">Groups that may add the tag without Manage; empty or left out means only people with Manage.</param>
/// <param name="RemovedBy">Groups that may remove the tag without Manage; empty or left out means only people with Manage.</param>
public sealed record AccessTagCreateRequest(
  string? Name,
  string? Color,
  string? Description,
  IReadOnlyList<AccessTagGrantRequest>? Grants,
  IReadOnlyList<Guid>? AddedBy = null,
  IReadOnlyList<Guid>? RemovedBy = null);
