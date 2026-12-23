namespace Scrinium.Core.Models;

/// <summary>An Access tag with its grants and its delegation (POC-5b).</summary>
/// <param name="Tag">The tag (<see cref="TagKind.Access"/>).</param>
/// <param name="Grants">Its grants, by group token.</param>
/// <param name="Delegates">Its delegation lines.</param>
public sealed record AccessTagDefinition(Tag Tag, IReadOnlyList<AccessTagGrant> Grants, IReadOnlyList<AccessTagDelegationEntry> Delegates)
{
  /// <summary>The groups that may add the tag without Manage.</summary>
  public IReadOnlyList<string> Adders => Delegates.Where(d => d.Right == AccessTagRight.Add).Select(d => d.GroupToken).ToList();

  /// <summary>The groups that may remove the tag without Manage.</summary>
  public IReadOnlyList<string> Removers => Delegates.Where(d => d.Right == AccessTagRight.Remove).Select(d => d.GroupToken).ToList();
}
