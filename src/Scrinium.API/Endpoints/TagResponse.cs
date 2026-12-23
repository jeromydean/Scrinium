using Scrinium.Core.Metadata;
using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>A tag as <c>GET /api/tags</c> returns it (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its colour's name from the palette, e.g. <c>teal</c>.</param>
/// <param name="Description">Its description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived: kept on documents and in filters, gone from pickers.</param>
/// <param name="Kind"><c>tag</c> or <c>access</c> (POC-5b).</param>
public sealed record TagResponse(Guid Id, string Name, string Color, string? Description, bool Archived, string Kind)
{
  /// <summary>Builds the response.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tag"/> is null.</exception>
  public static TagResponse From(Tag tag)
  {
    ArgumentNullException.ThrowIfNull(tag);
    return new TagResponse(tag.Id.Value, tag.Name, TagRules.ColorName(tag.Color), tag.Description, tag.IsArchived, TagRules.KindName(tag.Kind));
  }
}