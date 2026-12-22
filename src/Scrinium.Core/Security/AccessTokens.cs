using System.Security.Claims;

namespace Scrinium.Core.Security;

/// <summary>
/// Expands an authenticated identity into the polymorphic security tokens stored in ACLs
/// and in the search index's <c>access_tokens</c> field (on every sheet) (e.g. <c>user_123</c>, <c>role_admin</c>, <c>dept_finance</c>).
/// </summary>
public static class AccessTokens
{
  /// <summary>Prefix for user tokens.</summary>
  public const string UserPrefix = "user_";

  /// <summary>Prefix for role tokens.</summary>
  public const string RolePrefix = "role_";

  /// <summary>Prefix for department tokens.</summary>
  public const string DepartmentPrefix = "dept_";

  /// <summary>The claim type used for department membership.</summary>
  public const string DepartmentClaimType = "department";

  /// <summary>
  /// Builds the token set for <paramref name="principal"/>. Only the user id, role and
  /// department claims are used; an unauthenticated principal yields no tokens.
  /// </summary>
  /// <param name="principal">The current user.</param>
  /// <returns>The distinct tokens, in a stable order.</returns>
  public static IReadOnlyList<string> FromClaims(ClaimsPrincipal principal)
  {
    ArgumentNullException.ThrowIfNull(principal);

    if (principal.Identity?.IsAuthenticated != true)
    {
      return [];
    }

    List<string> tokens = [];
    foreach (Claim claim in principal.Claims)
    {
      string value = claim.Value.Trim();
      if (value.Length == 0)
      {
        continue;
      }

      string? token = claim.Type switch
      {
        ClaimTypes.NameIdentifier or "sub" => UserPrefix + value,
        ClaimTypes.Role or "role" => RolePrefix + value,
        DepartmentClaimType => DepartmentPrefix + value,
        _ => null,
      };

      if (token is not null && !tokens.Contains(token, StringComparer.Ordinal))
      {
        tokens.Add(token);
      }
    }

    return tokens;
  }

  /// <summary>
  /// Returns the subject of an authenticated <paramref name="principal"/>: the trimmed value of its
  /// first non-blank <c>sub</c> or <see cref="ClaimTypes.NameIdentifier"/> claim, the same value
  /// <see cref="FromClaims"/> turns into a <see cref="UserPrefix"/> token. <c>null</c> when there is none.
  /// </summary>
  /// <param name="principal">The current user.</param>
  public static string? FindSubject(ClaimsPrincipal principal)
  {
    ArgumentNullException.ThrowIfNull(principal);

    if (principal.Identity?.IsAuthenticated != true)
    {
      return null;
    }

    return principal.Claims
      .Where(c => c.Type is ClaimTypes.NameIdentifier or "sub")
      .Select(c => c.Value.Trim())
      .FirstOrDefault(v => v.Length > 0);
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
  /// Pass a root sheet's tokens: a child sheet's access is always its root's.
  /// </summary>
  /// <param name="allowedTokens">The tokens of the resource's ACL.</param>
  /// <param name="callerTokens">The caller's tokens.</param>
  public static bool Grants(IEnumerable<string> allowedTokens, IEnumerable<string> callerTokens)
  {
    ArgumentNullException.ThrowIfNull(allowedTokens);
    ArgumentNullException.ThrowIfNull(callerTokens);

    return allowedTokens.Intersect(Normalize(callerTokens), StringComparer.Ordinal).Any();
  }
}