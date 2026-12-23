namespace Scrinium.Client.Api;

/// <summary>A tag from <c>GET /api/tags</c> (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Color">The palette colour's name, e.g. "teal" (see <see cref="Metadata.TagPalette"/>).</param>
/// <param name="Description">What the tag is for, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived: hidden from pickers but still on its documents.</param>
/// <param name="Kind"><see cref="TagKinds.Tag"/> or <see cref="TagKinds.Access"/> (POC-5b).</param>
public sealed record TagSummary(Guid Id, string Name, string Color, string? Description, bool Archived, string Kind = TagKinds.Tag)
{
  /// <summary><c>true</c> for an Access tag (shown with a shield; adding or removing it changes access).</summary>
  public bool IsAccess => TagKinds.IsAccess(Kind);
}