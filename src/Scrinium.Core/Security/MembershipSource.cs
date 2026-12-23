namespace Scrinium.Core.Security;

/// <summary>Where a user's group memberships come from.</summary>
public enum MembershipSource
{
  /// <summary>The access token's groups claim; each new token replaces the user's memberships.</summary>
  Claims = 1,

  /// <summary>Keycloak's admin API, read when a new token arrives (Keycloak can't put group ids in tokens).</summary>
  Keycloak = 2,

  /// <summary>SCIM provisioning (SEC-7, not built yet).</summary>
  Scim = 3,
}