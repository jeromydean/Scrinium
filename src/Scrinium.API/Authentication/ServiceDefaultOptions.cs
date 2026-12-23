namespace Scrinium.API.Authentication;

/// <summary>
/// The group that gets Read on what a service client uploads (<c>Authentication:ServiceDefaults</c>); a
/// service without one falls back to <c>Access:DefaultGroup</c>.
/// </summary>
public sealed class ServiceDefaultOptions
{
  /// <summary>The provider's <see cref="IdentityProviderOptions.Name"/>.</summary>
  public string Provider { get; set; } = string.Empty;

  /// <summary>The service's client id.</summary>
  public string ClientId { get; set; } = string.Empty;

  /// <summary>The provider's group id.</summary>
  public string GroupId { get; set; } = string.Empty;
}