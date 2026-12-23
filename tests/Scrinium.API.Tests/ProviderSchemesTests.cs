using Microsoft.IdentityModel.Tokens;
using Scrinium.API.Authentication;

namespace Scrinium.API.Tests;

public sealed class ProviderSchemesTests
{
  private static readonly RsaSecurityKey Key = TestTokens.CreateSigningKey();

  private static readonly IReadOnlyList<IdentityProviderOptions> Providers =
  [
    new IdentityProviderOptions { Name = "keycloak", Issuer = TestTokens.Issuer, Audience = TestTokens.Audience },
    new IdentityProviderOptions { Name = "entra", Issuer = "https://login.example.test/tenant/v2.0", Audience = "api://scrinium" },
  ];

  [Fact]
  public void Select_TokenFromTheSecondProvider_PicksItsScheme()
  {
    string token = TestTokens.Create(Key, TestTokens.DevUserClaims(), issuer: Providers[1].Issuer);

    Assert.Equal("Provider:entra", ProviderSchemes.Select("Bearer " + token, Providers));
  }

  [Fact]
  public void Select_LowercaseBearer_PicksTheProvidersScheme()
  {
    string token = TestTokens.Create(Key, TestTokens.DevUserClaims());

    Assert.Equal("Provider:keycloak", ProviderSchemes.Select("bearer " + token, Providers));
  }

  [Fact]
  public void Select_UnknownIssuer_PicksTheUnknownIssuerScheme()
  {
    string token = TestTokens.Create(Key, TestTokens.DevUserClaims(), issuer: TestTokens.UnknownIssuer);

    Assert.Equal(ProviderSchemes.UnknownIssuer, ProviderSchemes.Select("Bearer " + token, Providers));
  }

  [Fact]
  public void Select_IssuerDifferingOnlyInATrailingSlash_IsUnknown()
  {
    string token = TestTokens.Create(Key, TestTokens.DevUserClaims(), issuer: TestTokens.Issuer + "/");

    Assert.Equal(ProviderSchemes.UnknownIssuer, ProviderSchemes.Select("Bearer " + token, Providers));
  }

  [Theory]
  [InlineData("Bearer not-a-jwt")]
  [InlineData("Bearer ")]
  public void Select_BearerThatIsNoJwt_PicksTheUnknownIssuerScheme(string authorization)
  {
    Assert.Equal(ProviderSchemes.UnknownIssuer, ProviderSchemes.Select(authorization, Providers));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("Basic dXNlcjpwYXNzd29yZA==")]
  public void Select_NoBearerToken_PicksTheFirstProviderToChallenge(string? authorization)
  {
    Assert.Equal("Provider:keycloak", ProviderSchemes.Select(authorization, Providers));
  }

  [Fact]
  public void Select_NoProviders_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => ProviderSchemes.Select(null, []));
  }

  [Fact]
  public void FindByIssuer_KnownAndUnknownIssuer_FindsOnlyTheExactMatch()
  {
    Assert.Same(Providers[1], ProviderSchemes.FindByIssuer(Providers[1].Issuer, Providers));
    Assert.Null(ProviderSchemes.FindByIssuer(TestTokens.UnknownIssuer, Providers));
    Assert.Null(ProviderSchemes.FindByIssuer(null, Providers));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void For_BlankName_ThrowsArgumentException(string name)
  {
    Assert.Throws<ArgumentException>(() => ProviderSchemes.For(name));
  }
}