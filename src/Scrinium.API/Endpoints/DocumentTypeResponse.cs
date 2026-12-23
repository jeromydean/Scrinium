using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>A document type as <c>GET /api/document-types</c> returns it (POC-5).</summary>
/// <param name="Id">The type's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived: kept on documents and in filters, gone from pickers.</param>
public sealed record DocumentTypeResponse(Guid Id, string Name, string? Description, bool Archived)
{
  /// <summary>Builds the response.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="type"/> is null.</exception>
  public static DocumentTypeResponse From(DocumentType type)
  {
    ArgumentNullException.ThrowIfNull(type);
    return new DocumentTypeResponse(type.Id.Value, type.Name, type.Description, type.IsArchived);
  }
}