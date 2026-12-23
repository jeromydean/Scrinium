using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One ACL row: a principal token's level on a bundle (SEC-1). Rows per source (POC-5b): at most one direct row per
/// bundle and token, plus one row per Access tag grant or hand-off.
/// </summary>
public sealed class Acl
{
  private Acl()
  {
  }

  /// <summary>Creates an entry.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> or <paramref name="resourceId"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="principalToken"/> is blank.</exception>
  public Acl(Identity id, Identity resourceId, string principalToken, AccessLevel level, AclSource source, DateTimeOffset createdAt, Identity? createdBy)
    : this(id, resourceId, new AccessEntry(principalToken, level, source), createdAt, createdBy)
  {
  }

  /// <summary>Creates a row from an entry, with its grant and tag ids.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">The token is blank, or a tag row lacks its grant or tag id, or a direct row has one.</exception>
  public Acl(Identity id, Identity resourceId, AccessEntry entry, DateTimeOffset createdAt, Identity? createdBy)
  {
    ArgumentNullException.ThrowIfNull(entry);
    string principalToken = entry.Token;
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(resourceId);
    ArgumentException.ThrowIfNullOrWhiteSpace(principalToken, nameof(entry));
    bool fromTag = entry.Source is AclSource.TagGrant or AclSource.TagHandOff;
    if (fromTag != (entry.RuleId is not null && entry.TagId is not null) || (!fromTag && (entry.RuleId is not null || entry.TagId is not null)))
    {
      throw new ArgumentException("Tag rows carry their grant and tag ids; direct rows carry neither.", nameof(entry));
    }

    Id = id;
    ResourceId = resourceId;
    PrincipalToken = principalToken;
    Level = entry.Level;
    Source = entry.Source;
    SourceRuleId = entry.RuleId;
    SourceTagId = entry.TagId;
    CreatedAt = createdAt;
    CreatedBy = createdBy;
  }

  /// <summary>The entry's id.</summary>
  public Identity Id { get; private set; } = null!; // Set by the constructor and by EF Core.

  /// <summary>The bundle.</summary>
  public Identity ResourceId { get; private set; } = null!; // Set by the constructor and by EF Core.

  /// <summary>The principal token (<see cref="PrincipalTokens"/>).</summary>
  public string PrincipalToken { get; private set; } = string.Empty;

  /// <summary>What the principal may do.</summary>
  public AccessLevel Level { get; private set; }

  /// <summary>Where the entry comes from.</summary>
  public AclSource Source { get; private set; }

  /// <summary>The Access tag grant that made a tag row (POC-5b); <c>null</c> for direct rows.</summary>
  public Identity? SourceRuleId { get; private set; }

  /// <summary>That grant's Access tag; <c>null</c> for direct rows.</summary>
  public Identity? SourceTagId { get; private set; }

  /// <summary>Whether this is a direct row (a person's or an upload default's).</summary>
  public bool IsDirect => SourceRuleId is null;

  /// <summary>When the entry was made or last changed.</summary>
  public DateTimeOffset CreatedAt { get; private set; }

  /// <summary>Who made or last changed it; <c>null</c> for system work.</summary>
  public Identity? CreatedBy { get; private set; }

  /// <summary>The entry as the access rules see it.</summary>
  public AccessEntry ToEntry() => new(PrincipalToken, Level, Source, SourceRuleId, SourceTagId);

  /// <summary>Changes the level and source, recording who did it and when. A direct row stays direct and a tag row keeps its ids.</summary>
  public void Change(AccessLevel level, AclSource source, DateTimeOffset at, Identity? by)
  {
    Level = level;
    Source = source;
    CreatedAt = at;
    CreatedBy = by;
  }
}