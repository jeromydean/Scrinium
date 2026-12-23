namespace Scrinium.API.Authentication;

/// <summary>Who the API trusts and how they are mapped, bound from the <see cref="SectionName"/> section (SEC-3, SEC-1).</summary>
public sealed class ScriniumAuthenticationOptions
{
  /// <summary>The configuration section these options are bound from.</summary>
  public const string SectionName = "Authentication";

  /// <summary>The trusted OIDC providers; a token from any other issuer gets 401.</summary>
  public List<IdentityProviderOptions> Providers { get; set; } = [];

  /// <summary>Role mappings from configuration, read-only in the API (POC-3 slice 2).</summary>
  public List<RoleMappingOptions> RoleMappings { get; set; } = [];

  /// <summary>Each service client's default group for its uploads.</summary>
  public List<ServiceDefaultOptions> ServiceDefaults { get; set; } = [];
}