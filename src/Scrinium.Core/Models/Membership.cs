using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// A user's membership of a group (SEC-3). Authorization reads only these rows; each source replaces a
/// user's rows as a whole, never adds to them.
/// </summary>
public sealed class Membership
{
  private Membership() { }

  /// <summary>The member (a user principal).</summary>
  public Identity PrincipalId { get; private set; } = default!;

  /// <summary>The group principal.</summary>
  public Identity GroupId { get; private set; } = default!;

  /// <summary>Where the membership came from.</summary>
  public MembershipSource Source { get; private set; }

  /// <summary>When the source last reported it.</summary>
  public DateTimeOffset UpdatedAt { get; private set; }

  /// <summary>Creates a membership row.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  public static Membership Create(Identity principalId, Identity groupId, MembershipSource source, DateTimeOffset at)
  {
    ArgumentNullException.ThrowIfNull(principalId);
    ArgumentNullException.ThrowIfNull(groupId);
    return new Membership { PrincipalId = principalId, GroupId = groupId, Source = source, UpdatedAt = at };
  }
}