using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>One ACL row as the access rules see it: a principal token's level on a bundle and where it comes from.</summary>
/// <param name="Token">The principal token (<see cref="PrincipalTokens"/>).</param>
/// <param name="Level">What the token's principal may do.</param>
/// <param name="Source">Where the row comes from.</param>
/// <param name="RuleId">The Access tag grant that made a <see cref="AclSource.TagGrant"/> or <see cref="AclSource.TagHandOff"/> row; <c>null</c> for direct rows.</param>
/// <param name="TagId">That grant's Access tag; <c>null</c> for direct rows.</param>
public sealed record AccessEntry(string Token, AccessLevel Level, AclSource Source, Identity? RuleId = null, Identity? TagId = null)
{
  /// <summary>Whether this is a direct row (a person's or an upload default's), as opposed to one from an Access tag.</summary>
  public bool IsDirect => RuleId is null;

  /// <summary>Returns one entry per distinct, non-blank token, each with <paramref name="level"/> and <paramref name="source"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public static IReadOnlyList<AccessEntry> ForTokens(IEnumerable<string> tokens, AccessLevel level, AclSource source)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    return PrincipalTokens.Normalize(tokens).Select(t => new AccessEntry(t, level, source)).ToList();
  }
}
