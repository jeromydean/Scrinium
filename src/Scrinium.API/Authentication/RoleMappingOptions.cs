namespace Scrinium.API.Authentication;

/// <summary>
/// One role mapping from configuration (<c>Authentication:RoleMappings</c>): the roles a provider group's
/// members, or a provider's service client, get. Read-only in the API; the bootstrap admin group is one.
/// </summary>
public sealed class RoleMappingOptions
{
  /// <summary>The provider's <see cref="IdentityProviderOptions.Name"/>.</summary>
  public string Provider { get; set; } = string.Empty;

  /// <summary>The provider's group id (never its name). Set this or <see cref="ClientId"/>.</summary>
  public string? GroupId { get; set; }

  /// <summary>A service client id, listed in the provider's <see cref="IdentityProviderOptions.ServiceClients"/>. Set this or <see cref="GroupId"/>.</summary>
  public string? ClientId { get; set; }

  /// <summary>Role keys from <see cref="Core.Security.DefaultRoles"/>, e.g. <c>contributor</c>.</summary>
  public List<string> Roles { get; set; } = [];
}