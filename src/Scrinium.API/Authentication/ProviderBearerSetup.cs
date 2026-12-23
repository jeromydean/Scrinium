using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace Scrinium.API.Authentication;

/// <summary>
/// Applies one provider's rules to its JWT bearer scheme (SEC-3). Kept pure, so the rules are tested without
/// a host: only RS256 and ES256, the provider's issuer and audience, <c>exp</c> required, 30 s clock skew, JWT
/// claim names kept, HTTPS metadata outside development, and <see cref="TokenRules"/> after the signature checks.
/// </summary>
public static class ProviderBearerSetup
{
  /// <summary>The only signing algorithms accepted.</summary>
  public static readonly IReadOnlyList<string> Algorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256];

  /// <summary>How far token times may be off.</summary>
  public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

  /// <summary>Configures <paramref name="bearer"/> for <paramref name="provider"/>.</summary>
  /// <param name="bearer">The scheme's handler options.</param>
  /// <param name="provider">The provider.</param>
  /// <param name="isDevelopment"><c>true</c> allows an <c>http://</c> issuer (the local Keycloak).</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static void Configure(JwtBearerOptions bearer, IdentityProviderOptions provider, bool isDevelopment)
  {
    ArgumentNullException.ThrowIfNull(bearer);
    ArgumentNullException.ThrowIfNull(provider);

    bearer.Authority = provider.Issuer;
    bearer.Audience = provider.Audience;
    bearer.RequireHttpsMetadata = !isDevelopment;

    // Claims keep their JWT names (sub, azp, groups); JSON arrays become one claim per element.
    bearer.MapInboundClaims = false;

    TokenValidationParameters parameters = bearer.TokenValidationParameters;
    parameters.ValidateIssuer = true;
    parameters.ValidIssuer = provider.Issuer;
    parameters.ValidateAudience = true;
    parameters.ValidAudience = provider.Audience;
    parameters.ValidateLifetime = true;
    parameters.RequireExpirationTime = true;
    parameters.RequireSignedTokens = true;
    parameters.ValidateIssuerSigningKey = true;
    parameters.ValidAlgorithms = Algorithms;
    parameters.ClockSkew = ClockSkew;
    parameters.NameClaimType = provider.DisplayNameClaim;

    bearer.Events ??= new JwtBearerEvents();
    bearer.Events.OnTokenValidated = context =>
    {
      List<Claim> claims = context.Principal?.Claims.ToList() ?? [];
      string? rejection = TokenRules.FindRejection(claims, provider);
      if (rejection is not null)
      {
        context.Fail(rejection);
      }

      return Task.CompletedTask;
    };
  }
}