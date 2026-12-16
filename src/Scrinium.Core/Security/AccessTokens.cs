using System.Security.Claims;

namespace Scrinium.Core.Security;

/// <summary>
/// Expands an authenticated identity into the polymorphic security tokens stored in ACLs
/// and in Solr's <c>allowed_access_tokens</c> field (e.g. <c>user_123</c>, <c>role_admin</c>, <c>dept_finance</c>).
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
}