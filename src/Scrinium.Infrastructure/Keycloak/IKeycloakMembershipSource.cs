using Scrinium.Core.Security;

namespace Scrinium.Infrastructure.Keycloak;

/// <summary>
/// Reads a user's groups from Keycloak's admin API: Keycloak's built-in token mappers give group names or
/// paths, never ids (checked on 26.8.3), and Scrinium keys groups by id.
/// </summary>
public interface IKeycloakMembershipSource
{
  /// <summary>Returns the groups of <paramref name="userId"/> (the token's <c>sub</c>) in <paramref name="realm"/>.</summary>
  /// <exception cref="MembershipUnavailableException">Keycloak could not be asked or refused.</exception>
  Task<IReadOnlyList<ExternalGroup>> GetGroupsAsync(KeycloakRealm realm, string userId, CancellationToken ct = default);
}