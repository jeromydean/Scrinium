using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Scrinium.API.Authentication;
using Scrinium.Core.Security;

namespace Scrinium.API.Tests;

public sealed class JwtAuthenticationSetupTests
{
  private static readonly JwtAuthenticationOptions DevSettings = new()
  {
    Authority = TestTokens.Issuer,
    Audience = TestTokens.Audience,
  };

  [Fact]
  public void Configure_Settings_AppliesAuthorityAndAudience()
  {
    JwtBearerOptions bearer = new();

    JwtAuthenticationSetup.Configure(bearer, DevSettings, isDevelopment: true);

    Assert.Equal(TestTokens.Issuer, bearer.Authority);
    Assert.Equal(TestTokens.Audience, bearer.Audience);
  }

  [Theory]
  [InlineData(true, false)]
  [InlineData(false, true)]
  public void Configure_Environment_RequiresHttpsMetadataOutsideDevelopmentOnly(bool isDevelopment, bool expectedRequireHttps)
  {
    JwtBearerOptions bearer = new();

    JwtAuthenticationSetup.Configure(bearer, DevSettings, isDevelopment);

    Assert.Equal(expectedRequireHttps, bearer.RequireHttpsMetadata);
  }

  [Fact]
  public async Task Configure_KeycloakDevToken_KeepsJwtClaimNamesAndSplitsArrayClaims()
  {
    RsaSecurityKey key = TestTokens.CreateSigningKey();
    ClaimsPrincipal principal = await ValidateWithConfiguredHandlerAsync(key, TestTokens.Create(key, TestTokens.DevUserClaims()));

    Assert.Equal(TestTokens.DevUserSubject, principal.FindFirst("sub")?.Value);
    Assert.Equal(["engineering"], principal.FindAll("department").Select(c => c.Value));
    Assert.Equal(["document:read", "user", "document:write"], principal.FindAll("role").Select(c => c.Value));
    Assert.True(principal.IsInRole("user"));
    Assert.Equal("devuser", principal.Identity?.Name);
  }

  [Fact]
  public async Task Configure_KeycloakDevToken_YieldsUserRoleAndDepartmentAccessTokens()
  {
    RsaSecurityKey key = TestTokens.CreateSigningKey();
    ClaimsPrincipal principal = await ValidateWithConfiguredHandlerAsync(key, TestTokens.Create(key, TestTokens.DevUserClaims()));

    IReadOnlyList<string> tokens = AccessTokens.FromClaims(principal);

    Assert.Contains("user_" + TestTokens.DevUserSubject, tokens);
    Assert.Contains("role_user", tokens);
    Assert.Contains("dept_engineering", tokens);
  }

  [Fact]
  public void Configure_NullBearer_ThrowsArgumentNullException()
  {
    // null! deliberately passes null past the nullable annotation to test the guard.
    Assert.Throws<ArgumentNullException>(() => JwtAuthenticationSetup.Configure(null!, DevSettings, isDevelopment: true));
  }

  [Theory]
  [InlineData("http://localhost:8180/realms/scrinium", "scrinium-api", true)]
  [InlineData("https://idp.example.com/realms/scrinium", "scrinium-api", true)]
  [InlineData("", "scrinium-api", false)]
  [InlineData("/realms/scrinium", "scrinium-api", false)]
  [InlineData("ftp://idp.example.com/realms/scrinium", "scrinium-api", false)]
  [InlineData("http://localhost:8180/realms/scrinium", "", false)]
  [InlineData("http://localhost:8180/realms/scrinium", "  ", false)]
  public void IsValid_Settings_RequiresAbsoluteHttpAuthorityAndAudience(string authority, string audience, bool expected)
  {
    JwtAuthenticationOptions settings = new() { Authority = authority, Audience = audience };

    Assert.Equal(expected, JwtAuthenticationSetup.IsValid(settings));
  }

  // Validates with the token handler and parameters Configure leaves on JwtBearerOptions, adding
  // only what the discovery document would supply (issuer and signing key).
  private static async Task<ClaimsPrincipal> ValidateWithConfiguredHandlerAsync(SecurityKey key, string token)
  {
    JwtBearerOptions bearer = new();
    JwtAuthenticationSetup.Configure(bearer, DevSettings, isDevelopment: true);

    TokenValidationParameters parameters = bearer.TokenValidationParameters.Clone();
    parameters.ValidIssuer = TestTokens.Issuer;
    parameters.ValidAudience = TestTokens.Audience;
    parameters.IssuerSigningKey = key;

    JsonWebTokenHandler handler = Assert.IsType<JsonWebTokenHandler>(Assert.Single(bearer.TokenHandlers));
    TokenValidationResult result = await handler.ValidateTokenAsync(token, parameters);

    Assert.True(result.IsValid, result.Exception?.Message);
    return new ClaimsPrincipal(result.ClaimsIdentity);
  }
}