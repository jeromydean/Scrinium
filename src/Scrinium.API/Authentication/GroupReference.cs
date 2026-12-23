namespace Scrinium.API.Authentication;

/// <summary>A provider group named in configuration: the provider's name and the group's id there.</summary>
public sealed class GroupReference
{
  /// <summary>The provider's <see cref="IdentityProviderOptions.Name"/>.</summary>
  public string Provider { get; set; } = string.Empty;

  /// <summary>The provider's group id.</summary>
  public string GroupId { get; set; } = string.Empty;
}