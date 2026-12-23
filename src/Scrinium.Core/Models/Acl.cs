using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>One ACL entry: a principal token's level on a bundle (SEC-1). One entry per bundle and token.</summary>
public sealed class Acl
{
  private Acl()
  {
  }

  /// <summary>Creates an entry.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> or <paramref name="resourceId"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="principalToken"/> is blank.</exception>
  public Acl(Identity id, Identity resourceId, string principalToken, AccessLevel level, AclSource source, DateTimeOffset createdAt, Identity? createdBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(resourceId);
    ArgumentException.ThrowIfNullOrWhiteSpace(principalToken);
    Id = id;
    ResourceId = resourceId;
    PrincipalToken = principalToken;
    Level = level;
    Source = source;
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

  /// <summary>The tag rule that made it (SEC-5); <c>null</c> until then.</summary>
  public Identity? SourceRuleId { get; private set; }

  /// <summary>When the entry was made or last changed.</summary>
  public DateTimeOffset CreatedAt { get; private set; }

  /// <summary>Who made or last changed it; <c>null</c> for system work.</summary>
  public Identity? CreatedBy { get; private set; }

  /// <summary>The entry as the access rules see it.</summary>
  public AccessEntry ToEntry() => new(PrincipalToken, Level, Source);

  /// <summary>Changes the level and source, recording who did it and when.</summary>
  public void Change(AccessLevel level, AclSource source, DateTimeOffset at, Identity? by)
  {
    Level = level;
    Source = source;
    CreatedAt = at;
    CreatedBy = by;
  }
}