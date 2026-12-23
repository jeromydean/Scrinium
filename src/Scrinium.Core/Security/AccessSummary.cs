namespace Scrinium.Core.Security;

/// <summary>
/// A bundle's ACL entries counted by kind (UI-14): what someone without Manage may know about who can
/// see a bundle. No token values and no names.
/// </summary>
/// <param name="People">Entries for single users (<see cref="PrincipalTokens.UserPrefix"/>).</param>
/// <param name="Groups">Entries for groups (<see cref="PrincipalTokens.GroupPrefix"/>).</param>
/// <param name="Roles">Entries for roles (<see cref="PrincipalTokens.RolePrefix"/>).</param>
/// <param name="Other">Entries of any other kind.</param>
public sealed record AccessSummary(int People, int Groups, int Roles, int Other)
{
  /// <summary>Counts distinct tokens by their prefix.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public static AccessSummary From(IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);

    int people = 0;
    int groups = 0;
    int roles = 0;
    int other = 0;
    foreach (string token in PrincipalTokens.Normalize(tokens))
    {
      if (token.StartsWith(PrincipalTokens.UserPrefix, StringComparison.Ordinal))
      {
        people++;
      }
      else if (token.StartsWith(PrincipalTokens.GroupPrefix, StringComparison.Ordinal))
      {
        groups++;
      }
      else if (token.StartsWith(PrincipalTokens.RolePrefix, StringComparison.Ordinal))
      {
        roles++;
      }
      else
      {
        other++;
      }
    }

    return new AccessSummary(people, groups, roles, other);
  }
}