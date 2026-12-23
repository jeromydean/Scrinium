using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One line of an Access tag's delegation (POC-5b): a group that may add, or remove, the tag on documents it can read,
/// without Manage. An empty set for a right means only people with Manage on the document may make that change.
/// </summary>
public sealed class AccessTagDelegationEntry
{
  private AccessTagDelegationEntry()
  {
  }

  /// <summary>The Access tag.</summary>
  public Identity TagId { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>The group's principal token (<see cref="PrincipalTokens.GroupPrefix"/>).</summary>
  public string GroupToken { get; private set; } = string.Empty;

  /// <summary>What the group may do.</summary>
  public AccessTagRight Right { get; private set; }

  /// <summary>Creates a delegation line.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tagId"/> is null.</exception>
  /// <exception cref="ArgumentException">The token isn't a group's, or the right is unknown.</exception>
  public static AccessTagDelegationEntry Create(Identity tagId, string groupToken, AccessTagRight right)
  {
    ArgumentNullException.ThrowIfNull(tagId);
    if (!AccessTagRules.IsGroupToken(groupToken))
    {
      throw new ArgumentException(AccessTagRules.GroupsOnlyMessage, nameof(groupToken));
    }

    if (!Enum.IsDefined(right))
    {
      throw new ArgumentException("Unknown delegation right.", nameof(right));
    }

    return new AccessTagDelegationEntry { TagId = tagId, GroupToken = groupToken, Right = right };
  }
}
