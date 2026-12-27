using System.Text.Json;
using Microsoft.OpenApi;
using Scrinium.API.Authentication;
using Scrinium.API.Swagger;

namespace Scrinium.API.Tests;

// ISSUE-1: Swagger UI's Authorize button (Authorization Code + PKCE against Keycloak), Development only.
public sealed class SwaggerSignInTests : IClassFixture<ScriniumApiFactory>
{
  private const string Realm = "http://localhost:8180/realms/scrinium";

  private readonly ScriniumApiFactory _factory;

  public SwaggerSignInTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Theory]
  [InlineData(Realm)]
  [InlineData(Realm + "/")]
  public void CreateScheme_KeycloakProvider_UsesTheRealmsEndpoints(string issuer)
  {
    OpenApiSecurityScheme? scheme = SwaggerSignIn.CreateScheme(new() { ClientId = "swagger" }, [Provider(issuer, keycloak: true)]);

    OpenApiOAuthFlow? flow = scheme?.Flows?.AuthorizationCode;
    Assert.NotNull(flow);
    Assert.Equal(new Uri(Realm + "/protocol/openid-connect/auth"), flow.AuthorizationUrl);
    Assert.Equal(new Uri(Realm + "/protocol/openid-connect/token"), flow.TokenUrl);
  }

  [Theory]
  [InlineData("", true)]
  [InlineData("swagger", false)]
  public void CreateScheme_NoClientIdOrNoKeycloak_ReturnsNull(string clientId, bool keycloak)
  {
    Assert.Null(SwaggerSignIn.CreateScheme(new() { ClientId = clientId }, [Provider(Realm, keycloak)]));
  }

  [Fact]
  public async Task Document_Development_OffersTheSignInForEveryEndpoint()
  {
    string json = await _factory.CreateClient().GetStringAsync("/swagger/v1/swagger.json", TestContext.Current.CancellationToken);

    using (JsonDocument document = JsonDocument.Parse(json))
    {
      JsonElement root = document.RootElement;
      JsonElement scheme = root.GetProperty("components").GetProperty("securitySchemes").GetProperty(SwaggerSignIn.SchemeName);
      Assert.True(scheme.GetProperty("flows").TryGetProperty("authorizationCode", out _));
      Assert.True(Assert.Single(root.GetProperty("security").EnumerateArray()).TryGetProperty(SwaggerSignIn.SchemeName, out _));
    }
  }

  [Fact]
  public async Task SwaggerUi_Development_SignsInWithTheConfiguredClientAndPkce()
  {
    HttpClient client = _factory.CreateClient();
    string script = await client.GetStringAsync("/swagger/index.js", TestContext.Current.CancellationToken);

    Assert.Contains("scrinium-swagger", script, StringComparison.Ordinal);
    Assert.Contains("\"usePkceWithAuthorizationCodeGrant\":true", script, StringComparison.Ordinal);
  }

  private static IdentityProviderOptions Provider(string issuer, bool keycloak)
  {
    return new IdentityProviderOptions { Name = "test", Issuer = issuer, Keycloak = keycloak ? new KeycloakMembershipOptions() : null };
  }
}