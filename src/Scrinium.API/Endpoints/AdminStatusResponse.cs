using Scrinium.Core.Metadata;
using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>A status as the Records manager's <c>/api/admin/statuses</c> returns it (WORK-1).</summary>
/// <param name="Id">The status's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its description, or <c>null</c>.</param>
/// <param name="Category"><c>new</c>, <c>in_progress</c>, <c>done</c> or <c>canceled</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
/// <param name="Documents">How many documents have it, whatever the caller may see.</param>
/// <param name="DocumentTypes">How many document types list it.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="CreatedBy">The creator's display name, or <c>null</c> when the principal is gone.</param>
public sealed record AdminStatusResponse(Guid Id, string Name, string? Description, string Category, bool Archived, int Documents, int DocumentTypes, DateTimeOffset CreatedAt, string? CreatedBy)
{
  /// <summary>Builds the response.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="status"/> is null.</exception>
  public static AdminStatusResponse From(Status status, int documents, int documentTypes, string? createdBy)
  {
    ArgumentNullException.ThrowIfNull(status);
    return new AdminStatusResponse(status.Id.Value, status.Name, status.Description, StatusRules.CategoryName(status.Category), status.IsArchived, documents, documentTypes, status.CreatedAt, createdBy);
  }
}