using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scrinium.API.Authentication;
using Swashbuckle.AspNetCore.SwaggerGen;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Scrinium.API.Swagger;

/// <summary>
/// The Authorize button of Swagger UI: Authorization Code + PKCE against the first configured Keycloak provider.
/// Other providers put their endpoints elsewhere, so they get no button.
/// </summary>
public static class SwaggerSignIn
{
  /// <summary>The name of the security scheme in the OpenAPI document.</summary>
  public const string SchemeName = "oidc";

  /// <summary>Registers the OpenAPI document, with the sign-in when a client id and a Keycloak provider are configured.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IServiceCollection AddScriniumSwagger(this IServiceCollection services, IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);
    services.AddEndpointsApiExplorer();
    services.AddSwaggerGen();
    services.AddOptions<SwaggerSignInOptions>().Bind(configuration.GetSection(SwaggerSignInOptions.SectionName));

    // Configured lazily, so the settings are read when the document is first asked for.
    services.AddOptions<SwaggerGenOptions>()
      .Configure<IOptions<SwaggerSignInOptions>, IConfiguration>((swagger, signIn, settings) =>
      {
        ScriniumAuthenticationOptions? authentication = settings.GetSection(ScriniumAuthenticationOptions.SectionName).Get<ScriniumAuthenticationOptions>();
        OpenApiSecurityScheme? scheme = CreateScheme(signIn.Value, authentication?.Providers ?? []);
        if (scheme is null)
        {
          return;
        }

        swagger.AddSecurityDefinition(SchemeName, scheme);
        swagger.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
          [new OpenApiSecuritySchemeReference(SchemeName, document)] = [],
        });
      });
    services.AddOptions<SwaggerUIOptions>()
      .Configure<IOptions<SwaggerSignInOptions>>((ui, signIn) =>
      {
        if (!string.IsNullOrWhiteSpace(signIn.Value.ClientId))
        {
          ui.OAuthClientId(signIn.Value.ClientId);
          ui.OAuthScopes("openid");
          ui.OAuthUsePkce();
        }
      });
    return services;
  }

  /// <summary>The sign-in's security scheme, or null when no client id or no Keycloak provider is configured.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static OpenApiSecurityScheme? CreateScheme(SwaggerSignInOptions signIn, IReadOnlyList<IdentityProviderOptions> providers)
  {
    ArgumentNullException.ThrowIfNull(signIn);
    ArgumentNullException.ThrowIfNull(providers);
    IdentityProviderOptions? provider = providers.FirstOrDefault(p => p.Keycloak is not null);
    if (string.IsNullOrWhiteSpace(signIn.ClientId) || provider is null)
    {
      return null;
    }

    // A relative address resolves against the realm only when the issuer ends with a slash.
    Uri realm = new(provider.Issuer.EndsWith('/') ? provider.Issuer : provider.Issuer + '/');
    return new OpenApiSecurityScheme
    {
      Type = SecuritySchemeType.OAuth2,
      Flows = new OpenApiOAuthFlows
      {
        AuthorizationCode = new OpenApiOAuthFlow
        {
          AuthorizationUrl = new Uri(realm, "protocol/openid-connect/auth"),
          TokenUrl = new Uri(realm, "protocol/openid-connect/token"),
          Scopes = new Dictionary<string, string> { ["openid"] = "Sign in" },
        },
      },
    };
  }
}