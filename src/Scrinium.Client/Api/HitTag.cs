namespace Scrinium.Client.Api;

/// <summary>A tag on a search hit (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Color">The palette colour's name, e.g. "teal".</param>
/// <param name="Kind"><see cref="TagKinds.Tag"/> or <see cref="TagKinds.Access"/> (POC-5b).</param>
public sealed record HitTag(Guid Id, string Name, string Color, string Kind = TagKinds.Tag)
{
  /// <summary><c>true</c> for an Access tag (shown with a shield).</summary>
  public bool IsAccess => TagKinds.IsAccess(Kind);
}