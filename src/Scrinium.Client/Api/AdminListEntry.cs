namespace Scrinium.Client.Api;

/// <summary>A tag or document type as a Records manager sees it (<c>/api/admin/tags</c>, <c>/api/admin/document-types</c>, POC-5).</summary>
/// <param name="Id">The entry's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">A tag's palette colour name, e.g. <c>teal</c>; <c>null</c> for a document type.</param>
/// <param name="Description">What it is for, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
/// <param name="Documents">How many documents carry it, whatever the caller may see.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="CreatedBy">The creator's display name, or <c>null</c> when unknown.</param>
public sealed record AdminListEntry(Guid Id, string Name, string? Color, string? Description, bool Archived, int Documents, DateTimeOffset CreatedAt, string? CreatedBy);