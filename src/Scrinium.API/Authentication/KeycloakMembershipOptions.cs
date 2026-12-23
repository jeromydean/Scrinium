namespace Scrinium.API.Authentication;

/// <summary>
/// The client-credentials client that reads group memberships from Keycloak's admin API (only the
/// <c>view-users</c> role of <c>realm-management</c>).
/// </summary>
public sealed class KeycloakMembershipOptions
{
  /// <summary>The client id, e.g. <c>scrinium-membership</c>.</summary>
  public string ClientId { get; set; } = string.Empty;

  /// <summary>The client secret. From user-secrets or the environment only, never <c>appsettings*.json</c>.</summary>
  public string ClientSecret { get; set; } = string.Empty;
}