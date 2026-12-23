using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>
/// Builds and checks the internal tokens stored in ACLs (<c>PrincipalToken</c>) and in the search index's
/// <c>access_tokens</c> field: a kind prefix and the GUID of a <see cref="Models.Principal"/>
/// (<c>u_</c> users, <c>g_</c> groups, <c>r_</c> roles). No provider value (subject, group name) is ever a token.
/// </summary>
public static class PrincipalTokens
{
  /// <summary>Prefix for user tokens.</summary>
  public const string UserPrefix = "u_";

  /// <summary>Prefix for group tokens.</summary>
  public const string GroupPrefix = "g_";

  /// <summary>Prefix for role tokens.</summary>
  public const string RolePrefix = "r_";

  /// <summary>The token of a user principal.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="principalId"/> is null.</exception>
  public static string ForUser(Identity principalId) => Build(UserPrefix, principalId);

  /// <summary>The token of a group principal.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="principalId"/> is null.</exception>
  public static string ForGroup(Identity principalId) => Build(GroupPrefix, principalId);

  /// <summary>The token of a role principal.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="principalId"/> is null.</exception>
  public static string ForRole(Identity principalId) => Build(RolePrefix, principalId);

  /// <summary>
  /// The token of a principal of <paramref name="kind"/>; <c>null</c> for <see cref="PrincipalKind.Service"/>,
  /// which never appears on an ACL.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="principalId"/> is null.</exception>
  public static string? For(PrincipalKind kind, Identity principalId) => kind switch
  {
    PrincipalKind.User => ForUser(principalId),
    PrincipalKind.Group => ForGroup(principalId),
    PrincipalKind.Role => ForRole(principalId),
    _ => null,
  };

  /// <summary>
  /// Reads a token back into its kind and principal id. <c>false</c> for anything that isn't a prefix
  /// followed by a 32-digit GUID.
  /// </summary>
  public static bool TryParse(string? token, out PrincipalKind kind, out Identity principalId)
  {
    kind = default;
    principalId = default!;
    if (token is null || token.Length != UserPrefix.Length + 32)
    {
      return false;
    }

    string prefix = token[..UserPrefix.Length];
    PrincipalKind? parsedKind = prefix switch
    {
      UserPrefix => PrincipalKind.User,
      GroupPrefix => PrincipalKind.Group,
      RolePrefix => PrincipalKind.Role,
      _ => null,
    };
    if (parsedKind is null || !Guid.TryParseExact(token[UserPrefix.Length..], "N", out Guid id))
    {
      return false;
    }

    kind = parsedKind.Value;
    principalId = Identity.FromGuid(id);
    return true;
  }

  /// <summary>Removes blank and duplicate tokens, keeping the first occurrence of each.</summary>
  /// <param name="tokens">The raw tokens.</param>
  /// <returns>The usable tokens.</returns>
  public static IReadOnlyList<string> Normalize(IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);

    return tokens
      .Where(t => !string.IsNullOrWhiteSpace(t))
      .Distinct(StringComparer.Ordinal)
      .ToList();
  }

  /// <summary>
  /// Returns <c>true</c> when any of <paramref name="callerTokens"/> is in <paramref name="allowedTokens"/>.
  /// Pass a bundle's tokens: a sheet's access is always its bundle's.
  /// </summary>
  /// <param name="allowedTokens">The tokens of the resource's ACL.</param>
  /// <param name="callerTokens">The caller's tokens.</param>
  public static bool Grants(IEnumerable<string> allowedTokens, IEnumerable<string> callerTokens)
  {
    ArgumentNullException.ThrowIfNull(allowedTokens);
    ArgumentNullException.ThrowIfNull(callerTokens);

    return allowedTokens.Intersect(Normalize(callerTokens), StringComparer.Ordinal).Any();
  }

  private static string Build(string prefix, Identity principalId)
  {
    ArgumentNullException.ThrowIfNull(principalId);
    return prefix + principalId.Value.ToString("N");
  }
}