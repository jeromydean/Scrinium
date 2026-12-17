namespace Scrinium.API.Authentication;

/// <summary>
/// Settings for validating JWT bearer access tokens, bound from the <see cref="SectionName"/>
/// configuration section. These are public values (issuer URL and audience), not secrets.
/// </summary>
public sealed class JwtAuthenticationOptions
{
  /// <summary>The configuration section these options are bound from.</summary>
  public const string SectionName = "Authentication:Jwt";

  /// <summary>
  /// The OpenID Connect authority that issues access tokens, e.g. a Keycloak realm URL. Its
  /// discovery document supplies the signing keys and the expected issuer.
  /// </summary>
  public string Authority { get; set; } = string.Empty;

  /// <summary>The audience (<c>aud</c>) an access token must carry to be accepted.</summary>
  public string Audience { get; set; } = string.Empty;
}