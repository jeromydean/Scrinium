using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One grant of an Access tag (POC-5b): while the tag is on a document, <see cref="GroupToken"/> has
/// <see cref="Level"/> on it through a <see cref="AclSource.TagGrant"/> row carrying this grant's <see cref="Id"/>.
/// One per tag and group.
/// </summary>
public sealed class AccessTagGrant
{
  private AccessTagGrant()
  {
  }

  /// <summary>The grant's id: the <c>SourceRuleId</c> of the ACL rows it makes.</summary>
  public Identity Id { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>The Access tag.</summary>
  public Identity TagId { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>The group's principal token (<see cref="PrincipalTokens.GroupPrefix"/>).</summary>
  public string GroupToken { get; private set; } = string.Empty;

  /// <summary>Read or Write (decision 4: tags grant at most Write).</summary>
  public AccessLevel Level { get; private set; }

  /// <summary>Whether removing the tag leaves the group Read (a <see cref="AclSource.TagHandOff"/> row).</summary>
  public bool KeepReadAfterHandOff { get; private set; }

  /// <summary>Starts at 1 and goes up with every change.</summary>
  public long Version { get; private set; } = 1;

  /// <summary>When the grant was made.</summary>
  public DateTimeOffset CreatedAt { get; private set; }

  /// <summary>Who made it.</summary>
  public Identity CreatedBy { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>When it last changed, or <c>null</c>.</summary>
  public DateTimeOffset? ChangedAt { get; private set; }

  /// <summary>Who last changed it, or <c>null</c>.</summary>
  public Identity? ChangedBy { get; private set; }

  /// <summary>Creates a grant.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentException">The token isn't a group's, or the level isn't Read or Write.</exception>
  public static AccessTagGrant Create(Identity id, Identity tagId, string groupToken, AccessLevel level, bool keepReadAfterHandOff, DateTimeOffset at, Identity createdBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(tagId);
    ArgumentNullException.ThrowIfNull(createdBy);
    if (!AccessTagRules.IsGroupToken(groupToken))
    {
      throw new ArgumentException(AccessTagRules.GroupsOnlyMessage, nameof(groupToken));
    }

    CheckLevel(level);
    return new AccessTagGrant
    {
      Id = id,
      TagId = tagId,
      GroupToken = groupToken,
      Level = level,
      KeepReadAfterHandOff = keepReadAfterHandOff,
      CreatedAt = at,
      CreatedBy = createdBy,
    };
  }

  /// <summary>Changes the level and hand-off setting; when either changed, bumps the version and records who and when.</summary>
  /// <returns><c>true</c> when anything changed.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="by"/> is null.</exception>
  /// <exception cref="ArgumentException">The level isn't Read or Write.</exception>
  public bool Change(AccessLevel level, bool keepReadAfterHandOff, DateTimeOffset at, Identity by)
  {
    ArgumentNullException.ThrowIfNull(by);
    CheckLevel(level);
    if (level == Level && keepReadAfterHandOff == KeepReadAfterHandOff)
    {
      return false;
    }

    Level = level;
    KeepReadAfterHandOff = keepReadAfterHandOff;
    Version++;
    ChangedAt = at;
    ChangedBy = by;
    return true;
  }

  private static void CheckLevel(AccessLevel level)
  {
    if (!AccessTagRules.IsGrantLevel(level))
    {
      throw new ArgumentException(AccessTagRules.LevelMessage, nameof(level));
    }
  }
}
