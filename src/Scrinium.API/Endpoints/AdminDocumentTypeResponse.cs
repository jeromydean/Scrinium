using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>A document type as the Records manager's <c>/api/admin/document-types</c> returns it (POC-5).</summary>
/// <param name="Id">The type's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
/// <param name="Documents">How many documents have it, whatever the caller may see.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="CreatedBy">The creator's display name, or <c>null</c> when the principal is gone.</param>
/// <param name="StatusIds">The type's statuses in order (WORK-1).</param>
public sealed record AdminDocumentTypeResponse(Guid Id, string Name, string? Description, bool Archived, int Documents, DateTimeOffset CreatedAt, string? CreatedBy, IReadOnlyList<Guid> StatusIds)
{
  /// <summary>Builds the response.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="type"/> is null.</exception>
  public static AdminDocumentTypeResponse From(DocumentType type, int documents, string? createdBy)
  {
    ArgumentNullException.ThrowIfNull(type);
    return new AdminDocumentTypeResponse(type.Id.Value, type.Name, type.Description, type.IsArchived, documents, type.CreatedAt, createdBy, type.StatusIds.Select(s => s.Value).ToList());
  }
}