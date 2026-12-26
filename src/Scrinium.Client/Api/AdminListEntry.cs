namespace Scrinium.Client.Api;

/// <summary>A tag, document type or status as a Records manager sees it (<c>/api/admin/tags</c>, <c>/api/admin/document-types</c>, POC-5; <c>/api/admin/statuses</c>, WORK-1).</summary>
/// <param name="Id">The entry's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">A tag's palette colour name, e.g. <c>teal</c>; <c>null</c> for a document type.</param>
/// <param name="Description">What it is for, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
/// <param name="Documents">How many documents carry it, whatever the caller may see.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="CreatedBy">The creator's display name, or <c>null</c> when unknown.</param>
/// <param name="Category">A status's category (WORK-1), one of <see cref="StatusCategories"/>; <c>null</c> for the other lists.</param>
/// <param name="StatusIds">A document type's statuses in order (WORK-1); <c>null</c> for the other lists.</param>
/// <param name="DocumentTypes">How many document types use a status (WORK-1); 0 for the other lists.</param>
public sealed record AdminListEntry(
  Guid Id,
  string Name,
  string? Color,
  string? Description,
  bool Archived,
  int Documents,
  DateTimeOffset CreatedAt,
  string? CreatedBy,
  string? Category = null,
  IReadOnlyList<Guid>? StatusIds = null,
  int DocumentTypes = 0);