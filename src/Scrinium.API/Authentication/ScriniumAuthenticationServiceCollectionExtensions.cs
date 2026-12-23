using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Scrinium.Core.Security;
using Scrinium.Infrastructure.Keycloak;

namespace Scrinium.API.Authentication;

/// <summary>Registers authentication against the configured identity providers (SEC-3).</summary>
public static class ScriniumAuthenticationServiceCollectionExtensions
{
  /// <summary>
  /// Adds one JWT bearer scheme per provider in <see cref="ScriniumAuthenticationOptions.SectionName"/>, a default
  /// policy scheme that picks the provider by the token's issuer, the principal resolver and authorization.
  /// The options are checked at startup.
  /// </summary>
  /// <param name="services">The service collection.</param>
  /// <param name="configuration">The app configuration.</param>
  /// <returns>The same service collection.</returns>
  public static IServiceCollection AddScriniumAuthentication(this IServiceCollection services, IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);

    IConfigurationSection section = configuration.GetSection(ScriniumAuthenticationOptions.SectionName);
    services.AddOptions<ScriniumAuthenticationOptions>().Bind(section).ValidateOnStart();
    services.AddSingleton<IValidateOptions<ScriniumAuthenticationOptions>, ScriniumAuthenticationOptionsValidator>();

    // Scheme names are fixed when the app is built, so the providers are read here as well.
    ScriniumAuthenticationOptions settings = section.Get<ScriniumAuthenticationOptions>() ?? new ScriniumAuthenticationOptions();

    AuthenticationBuilder authentication = services.AddAuthentication(ProviderSchemes.Policy);
    authentication.AddPolicyScheme(ProviderSchemes.Policy, ProviderSchemes.Policy, policy =>
      policy.ForwardDefaultSelector = context => ProviderSchemes.Select(
        context.Request.Headers.Authorization.ToString(),
        context.RequestServices.GetRequiredService<IOptions<ScriniumAuthenticationOptions>>().Value.Providers));
    authentication.AddScheme<AuthenticationSchemeOptions, UnknownIssuerHandler>(ProviderSchemes.UnknownIssuer, null);

    foreach (IdentityProviderOptions provider in settings.Providers.Where(p => !string.IsNullOrWhiteSpace(p.Name)))
    {
      string scheme = ProviderSchemes.For(provider.Name);
      authentication.AddJwtBearer(scheme);
      services.AddOptions<JwtBearerOptions>(scheme)
        .Configure<IOptions<ScriniumAuthenticationOptions>, IHostEnvironment>((bearer, options, environment) =>
        {
          // The bound options, so a secret from user-secrets or the environment is the one used.
          IdentityProviderOptions current = options.Value.Providers.First(p => string.Equals(p.Name, provider.Name, StringComparison.OrdinalIgnoreCase));
          ProviderBearerSetup.Configure(bearer, current, environment.IsDevelopment());
        });
    }

    services.AddMemoryCache();
    services.AddScoped<CurrentPrincipal>();
    services.AddScoped<ICurrentPrincipal>(provider => provider.GetRequiredService<CurrentPrincipal>());
    services.AddScoped<PrincipalResolver>();
    services.AddOptions<AccessOptions>().Bind(configuration.GetSection(AccessOptions.SectionName));
    services.AddSingleton<AccessDirectory>();
    services.AddHostedService<AccessSetupService>();
    services.AddScoped<IRoleResolver, RoleResolver>();
    services.AddScoped<IAuthorizationHandler, PermissionHandler>();
    services.AddSingleton<KeycloakMembershipCache>();
    services.AddHttpClient<IKeycloakMembershipSource, KeycloakMembershipSource>();

    services.AddAuthorization();
    return services;
  }

  /// <summary>Resolves the caller after authentication; call between <c>UseAuthentication</c> and <c>UseAuthorization</c>.</summary>
  public static IApplicationBuilder UseScriniumPrincipal(this IApplicationBuilder app)
  {
    ArgumentNullException.ThrowIfNull(app);
    return app.UseMiddleware<CurrentPrincipalMiddleware>();
  }
}