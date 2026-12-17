using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Scrinium.API.Authentication;

/// <summary>
/// Applies <see cref="JwtAuthenticationOptions"/> to the JWT bearer handler. Kept pure so the
/// claim mapping can be tested without a host or an identity provider.
/// </summary>
public static class JwtAuthenticationSetup
{
  /// <summary>The claim the user's display name is read from (Keycloak's login name).</summary>
  public const string NameClaimType = "preferred_username";

  /// <summary>The claim roles are read from (the realm's "realm roles as role" mapper).</summary>
  public const string RoleClaimType = "role";

  /// <summary>
  /// Configures <paramref name="bearer"/> from <paramref name="settings"/>. Inbound claim mapping
  /// is turned off so claims keep their JWT names (<c>sub</c>, <c>role</c>, <c>department</c>),
  /// which <see cref="Core.Security.AccessTokens.FromClaims"/> reads; JSON array claims
  /// such as <c>role</c> become one claim per element.
  /// </summary>
  /// <param name="bearer">The handler options to configure.</param>
  /// <param name="settings">The validated settings.</param>
  /// <param name="isDevelopment">
  /// <c>true</c> allows an <c>http://</c> authority (the local Keycloak); otherwise HTTPS metadata is required.
  /// </param>
  public static void Configure(JwtBearerOptions bearer, JwtAuthenticationOptions settings, bool isDevelopment)
  {
    ArgumentNullException.ThrowIfNull(bearer);
    ArgumentNullException.ThrowIfNull(settings);

    bearer.Authority = settings.Authority;
    bearer.Audience = settings.Audience;
    bearer.RequireHttpsMetadata = !isDevelopment;
    bearer.MapInboundClaims = false;
    bearer.TokenValidationParameters.NameClaimType = NameClaimType;
    bearer.TokenValidationParameters.RoleClaimType = RoleClaimType;
  }

  /// <summary>Returns <c>true</c> when the authority is an absolute HTTP(S) URL and the audience is set.</summary>
  /// <param name="settings">The settings to check.</param>
  public static bool IsValid(JwtAuthenticationOptions settings)
  {
    ArgumentNullException.ThrowIfNull(settings);

    return !string.IsNullOrWhiteSpace(settings.Audience)
      && Uri.TryCreate(settings.Authority, UriKind.Absolute, out Uri? authority)
      && (authority.Scheme == Uri.UriSchemeHttps || authority.Scheme == Uri.UriSchemeHttp);
  }
}