using Scrinium.API.Authentication;
using Scrinium.Core.Security;

namespace Scrinium.API.Tests;

public sealed class ScriniumAuthenticationValidationTests
{
  [Fact]
  public void Validate_OneUsableProvider_ReturnsNoErrors()
  {
    Assert.Empty(ScriniumAuthenticationValidation.Validate(Options(Provider())));
  }

  [Fact]
  public void Validate_KeycloakSourceWithClientAndRealmIssuer_ReturnsNoErrors()
  {
    IdentityProviderOptions provider = Provider();
    provider.MembershipSource = MembershipSource.Keycloak;
    provider.Keycloak = new KeycloakMembershipOptions { ClientId = "scrinium-membership", ClientSecret = "secret" };

    Assert.Empty(ScriniumAuthenticationValidation.Validate(Options(provider)));
  }

  [Fact]
  public void Validate_NoProviders_ReturnsAnError()
  {
    Assert.Contains("at least one identity provider", Assert.Single(ScriniumAuthenticationValidation.Validate(Options())));
  }

  [Theory]
  [InlineData("", "Name must be set")]
  [InlineData("   ", "Name must be set")]
  public void Validate_BlankName_ReturnsAnError(string name, string expected)
  {
    IdentityProviderOptions provider = Provider();
    provider.Name = name;

    Assert.Contains(expected, Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Theory]
  [InlineData("")]
  [InlineData("realms/scrinium")]
  [InlineData("ftp://idp.example.test/realms/scrinium")]
  public void Validate_IssuerNotAnHttpUrl_ReturnsAnError(string issuer)
  {
    IdentityProviderOptions provider = Provider();
    provider.Issuer = issuer;

    Assert.Contains("Issuer must be an absolute http(s) URL", Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Fact]
  public void Validate_SameNameTwice_ReturnsAnError()
  {
    IdentityProviderOptions other = Provider();
    other.Name = "KEYCLOAK";
    other.Issuer = "https://idp.example.test/realms/other";

    string error = Assert.Single(ScriniumAuthenticationValidation.Validate(Options(Provider(), other)));

    Assert.StartsWith("Authentication:Providers:1:Name", error);
  }

  [Fact]
  public void Validate_SameIssuerTwice_ReturnsAnError()
  {
    IdentityProviderOptions other = Provider();
    other.Name = "second";

    string error = Assert.Single(ScriniumAuthenticationValidation.Validate(Options(Provider(), other)));

    Assert.StartsWith("Authentication:Providers:1:Issuer", error);
  }

  [Fact]
  public void Validate_NoAudience_ReturnsAnError()
  {
    IdentityProviderOptions provider = Provider();
    provider.Audience = " ";

    Assert.Contains("Audience must be set", Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Fact]
  public void Validate_BlankSubjectClaim_ReturnsAnError()
  {
    IdentityProviderOptions provider = Provider();
    provider.SubjectClaims = ["tid", ""];

    Assert.Contains("blank claim", Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Theory]
  [InlineData("email")]
  [InlineData("upn")]
  public void Validate_EmailAsSubject_ReturnsAnError(string claim)
  {
    IdentityProviderOptions provider = Provider();
    provider.EmailClaim = "upn";
    provider.SubjectClaims = [claim];

    Assert.Contains("cannot use the email", Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Fact]
  public void Validate_KeycloakSourceWithoutSecret_ReturnsAnError()
  {
    IdentityProviderOptions provider = Provider();
    provider.MembershipSource = MembershipSource.Keycloak;
    provider.Keycloak = new KeycloakMembershipOptions { ClientId = "scrinium-membership" };

    Assert.Contains("ClientSecret must be set", Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Fact]
  public void Validate_KeycloakSourceWithoutKeycloakSection_ReturnsAnError()
  {
    IdentityProviderOptions provider = Provider();
    provider.MembershipSource = MembershipSource.Keycloak;

    Assert.Contains("ClientSecret must be set", Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Fact]
  public void Validate_KeycloakSourceWithAnIssuerThatIsNoRealm_ReturnsAnError()
  {
    IdentityProviderOptions provider = Provider();
    provider.Issuer = "https://login.example.test/tenant/v2.0";
    provider.MembershipSource = MembershipSource.Keycloak;
    provider.Keycloak = new KeycloakMembershipOptions { ClientId = "scrinium-membership", ClientSecret = "secret" };

    Assert.Contains("Keycloak realm URL", Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Fact]
  public void Validate_UnknownMembershipSource_ReturnsAnError()
  {
    IdentityProviderOptions provider = Provider();
    provider.MembershipSource = MembershipSource.Scim;

    Assert.Contains("MembershipSource must be Claims or Keycloak", Assert.Single(ScriniumAuthenticationValidation.Validate(Options(provider))));
  }

  [Fact]
  public void Validate_Null_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => ScriniumAuthenticationValidation.Validate(null!));
  }

  [Fact]
  public void Validate_GroupAndServiceRoleMappingsAndServiceDefault_ReturnsNoErrors()
  {
    ScriniumAuthenticationOptions options = Options(ProviderWithService());
    options.RoleMappings = [GroupMapping("contributor"), new RoleMappingOptions { Provider = "keycloak", ClientId = "importer", Roles = ["import-service"] }];
    options.ServiceDefaults = [new ServiceDefaultOptions { Provider = "keycloak", ClientId = "importer", GroupId = "imports" }];

    Assert.Empty(ScriniumAuthenticationValidation.Validate(options));
  }

  [Fact]
  public void Validate_RoleMappingForAnUnknownProvider_ReturnsAnError()
  {
    ScriniumAuthenticationOptions options = Options(Provider());
    RoleMappingOptions mapping = GroupMapping("contributor");
    mapping.Provider = "other";
    options.RoleMappings = [mapping];

    Assert.Equal("Authentication:RoleMappings:0:Provider 'other' is not a configured provider.", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  [Theory]
  [InlineData(null, null)]
  [InlineData("group-1", "importer")]
  public void Validate_RoleMappingWithoutExactlyOneTarget_ReturnsAnError(string? groupId, string? clientId)
  {
    ScriniumAuthenticationOptions options = Options(ProviderWithService());
    options.RoleMappings = [new RoleMappingOptions { Provider = "keycloak", GroupId = groupId, ClientId = clientId, Roles = ["contributor"] }];

    Assert.Contains("exactly one of GroupId and ClientId", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  [Fact]
  public void Validate_RoleMappingForAClientThatIsNotAService_ReturnsAnError()
  {
    ScriniumAuthenticationOptions options = Options(Provider());
    options.RoleMappings = [new RoleMappingOptions { Provider = "keycloak", ClientId = "importer", Roles = ["import-service"] }];

    Assert.Contains("is not one of the provider's ServiceClients", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  [Fact]
  public void Validate_RoleMappingWithoutRoles_ReturnsAnError()
  {
    ScriniumAuthenticationOptions options = Options(Provider());
    options.RoleMappings = [GroupMapping()];

    Assert.Contains("Roles must list at least one role", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  [Fact]
  public void Validate_RoleMappingWithAnUnknownRole_ReturnsAnError()
  {
    ScriniumAuthenticationOptions options = Options(Provider());
    options.RoleMappings = [GroupMapping("owner")];

    Assert.Contains("unknown role 'owner'", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  [Fact]
  public void Validate_RoleMappingOfUser_ReturnsAnError()
  {
    ScriniumAuthenticationOptions options = Options(Provider());
    options.RoleMappings = [GroupMapping("user")];

    Assert.Contains("can't map 'user'", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  [Fact]
  public void Validate_ServiceDefaultForAClientThatIsNotAService_ReturnsAnError()
  {
    ScriniumAuthenticationOptions options = Options(Provider());
    options.ServiceDefaults = [new ServiceDefaultOptions { Provider = "keycloak", ClientId = "importer", GroupId = "imports" }];

    Assert.Contains("is not one of the provider's ServiceClients", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  [Fact]
  public void Validate_ServiceDefaultWithoutGroup_ReturnsAnError()
  {
    ScriniumAuthenticationOptions options = Options(ProviderWithService());
    options.ServiceDefaults = [new ServiceDefaultOptions { Provider = "keycloak", ClientId = "importer", GroupId = " " }];

    Assert.Contains("GroupId must be set", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  [Fact]
  public void Validate_ServiceDefaultForAnUnknownProvider_ReturnsAnError()
  {
    ScriniumAuthenticationOptions options = Options(ProviderWithService());
    options.ServiceDefaults = [new ServiceDefaultOptions { Provider = "other", ClientId = "importer", GroupId = "imports" }];

    Assert.Contains("is not a configured provider", Assert.Single(ScriniumAuthenticationValidation.Validate(options)));
  }

  private static IdentityProviderOptions ProviderWithService()
  {
    IdentityProviderOptions provider = Provider();
    provider.ServiceClients = ["importer"];
    return provider;
  }

  private static RoleMappingOptions GroupMapping(params string[] roles) => new() { Provider = "keycloak", GroupId = "group-1", Roles = [.. roles] };

  private static IdentityProviderOptions Provider() => new()
  {
    Name = "keycloak",
    Issuer = "https://idp.example.test/realms/scrinium",
    Audience = "scrinium-api",
  };

  private static ScriniumAuthenticationOptions Options(params IdentityProviderOptions[] providers) => new() { Providers = [.. providers] };
}