using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace Scrinium.API.Authentication;

/// <summary>Registers JWT bearer authentication for the API.</summary>
public static class JwtAuthenticationServiceCollectionExtensions
{
  /// <summary>
  /// Adds JWT bearer authentication (the default scheme) and authorization. Settings are bound
  /// from <see cref="JwtAuthenticationOptions.SectionName"/> and checked at startup.
  /// </summary>
  /// <param name="services">The service collection.</param>
  /// <param name="configuration">The app configuration.</param>
  /// <returns>The same service collection.</returns>
  public static IServiceCollection AddScriniumJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);

    services.AddOptions<JwtAuthenticationOptions>()
      .Bind(configuration.GetSection(JwtAuthenticationOptions.SectionName))
      .Validate(
        JwtAuthenticationSetup.IsValid,
        $"{JwtAuthenticationOptions.SectionName}: Authority must be an absolute http(s) URL and Audience must be set.")
      .ValidateOnStart();

    services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

    services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
      .Configure<IOptions<JwtAuthenticationOptions>, IHostEnvironment>((bearer, settings, environment) =>
        JwtAuthenticationSetup.Configure(bearer, settings.Value, environment.IsDevelopment()));

    services.AddAuthorization();
    return services;
  }
}