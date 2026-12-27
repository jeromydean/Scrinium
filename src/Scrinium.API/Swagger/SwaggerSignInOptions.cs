namespace Scrinium.API.Swagger;

/// <summary>How Swagger UI signs in, bound from the <see cref="SectionName"/> section. Development only.</summary>
public sealed class SwaggerSignInOptions
{
  /// <summary>The configuration section these options are bound from.</summary>
  public const string SectionName = "Swagger";

  /// <summary>The public OIDC client Swagger UI signs in with (Authorization Code + PKCE); empty means no Authorize button.</summary>
  public string ClientId { get; set; } = string.Empty;
}