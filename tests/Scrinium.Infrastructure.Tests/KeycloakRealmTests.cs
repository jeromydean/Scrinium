using Scrinium.Infrastructure.Keycloak;

namespace Scrinium.Infrastructure.Tests;

public sealed class KeycloakRealmTests
{
  [Theory]
  [InlineData("http://localhost:8180/realms/scrinium", true)]
  [InlineData("https://sso.example.test/auth/realms/scrinium/", true)]
  [InlineData("https://sso.example.test/realms/", false)]
  [InlineData("https://sso.example.test/realms/a/b", false)]
  [InlineData("https://login.example.test/tenant/v2.0", false)]
  [InlineData("ftp://sso.example.test/realms/scrinium", false)]
  [InlineData("", false)]
  [InlineData(null, false)]
  public void IsRealmIssuer_Issuer_IsTrueOnlyForARealmUrl(string? issuer, bool expected)
  {
    Assert.Equal(expected, KeycloakRealm.IsRealmIssuer(issuer));
  }

  [Fact]
  public void TokenEndpoint_RealmIssuer_IsTheRealmsOpenIdConnectTokenUrl()
  {
    KeycloakRealm realm = new("http://localhost:8180/realms/scrinium", "client", "secret");

    Assert.Equal("http://localhost:8180/realms/scrinium/protocol/openid-connect/token", realm.TokenEndpoint.AbsoluteUri);
  }

  [Fact]
  public void UserGroupsEndpoint_IssuerUnderAPathPrefix_KeepsThePrefixAndEscapesTheUserId()
  {
    KeycloakRealm realm = new("https://sso.example.test/auth/realms/scrinium", "client", "secret");

    Uri uri = realm.UserGroupsEndpoint("a b/c", first: 100, max: 100);

    Assert.Equal("https://sso.example.test/auth/admin/realms/scrinium/users/a%20b%2Fc/groups?briefRepresentation=true&first=100&max=100", uri.AbsoluteUri);
  }

  [Fact]
  public void TokenEndpoint_IssuerThatIsNoRealm_ThrowsInvalidOperationException()
  {
    KeycloakRealm realm = new("https://login.example.test/tenant/v2.0", "client", "secret");

    Assert.Throws<InvalidOperationException>(() => realm.TokenEndpoint);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void UserGroupsEndpoint_BlankUserId_ThrowsArgumentException(string userId)
  {
    KeycloakRealm realm = new("http://localhost:8180/realms/scrinium", "client", "secret");

    Assert.Throws<ArgumentException>(() => realm.UserGroupsEndpoint(userId, 0, 100));
  }
}