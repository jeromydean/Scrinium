namespace Scrinium.Core.Security;

/// <summary>
/// A bundle's ACL entries counted by kind (UI-14): what someone without Manage may know about who can
/// see a bundle. No token values and no names.
/// </summary>
/// <param name="Roles">Entries for roles (<see cref="AccessTokens.RolePrefix"/>).</param>
/// <param name="Departments">Entries for departments (<see cref="AccessTokens.DepartmentPrefix"/>).</param>
/// <param name="People">Entries for single users (<see cref="AccessTokens.UserPrefix"/>).</param>
/// <param name="Other">Entries of any other kind.</param>
public sealed record AccessSummary(int Roles, int Departments, int People, int Other)
{
  /// <summary>Counts distinct tokens by their prefix.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public static AccessSummary From(IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);

    int roles = 0;
    int departments = 0;
    int people = 0;
    int other = 0;
    foreach (string token in AccessTokens.Normalize(tokens))
    {
      if (token.StartsWith(AccessTokens.RolePrefix, StringComparison.Ordinal))
      {
        roles++;
      }
      else if (token.StartsWith(AccessTokens.DepartmentPrefix, StringComparison.Ordinal))
      {
        departments++;
      }
      else if (token.StartsWith(AccessTokens.UserPrefix, StringComparison.Ordinal))
      {
        people++;
      }
      else
      {
        other++;
      }
    }

    return new AccessSummary(roles, departments, people, other);
  }
}