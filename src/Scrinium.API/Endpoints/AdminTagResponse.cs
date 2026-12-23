using Scrinium.Core.Metadata;
using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>A tag as the Records manager's <c>/api/admin/tags</c> returns it (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its colour's name.</param>
/// <param name="Description">Its description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
/// <param name="Documents">How many documents carry it, whatever the caller may see.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="CreatedBy">The creator's display name, or <c>null</c> when the principal is gone.</param>
public sealed record AdminTagResponse(Guid Id, string Name, string Color, string? Description, bool Archived, int Documents, DateTimeOffset CreatedAt, string? CreatedBy)
{
  /// <summary>Builds the response.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tag"/> is null.</exception>
  public static AdminTagResponse From(Tag tag, int documents, string? createdBy)
  {
    ArgumentNullException.ThrowIfNull(tag);
    return new AdminTagResponse(tag.Id.Value, tag.Name, TagRules.ColorName(tag.Color), tag.Description, tag.IsArchived, documents, tag.CreatedAt, createdBy);
  }
}