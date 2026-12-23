using System.Security.Claims;
using Scrinium.API.Authentication;

namespace Scrinium.API.Tests;

public sealed class TokenRulesTests
{
  private const string Tenant = "7e4a0000-0000-4000-8000-0000000000aa";
  private const string ObjectId = "0b1ec700-0000-4000-8000-000000000001";

  [Fact]
  public void FindRejection_TokenWithSubject_IsAccepted()
  {
    Assert.Null(TokenRules.FindRejection([new Claim("sub", "abc")], Provider()));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void FindRejection_NoSubject_IsRefused(string? subject)
  {
    List<Claim> claims = subject is null ? [] : [new Claim("sub", subject)];

    Assert.Equal("The token has no subject.", TokenRules.FindRejection(claims, Provider()));
  }

  [Fact]
  public void FindRejection_ServiceTokenWithoutTheUsersSubjectClaims_IsAccepted()
  {
    IdentityProviderOptions provider = EntraProvider();
    provider.ServiceClients = ["import"];

    Assert.Null(TokenRules.FindRejection([new Claim("azp", "import"), new Claim("tid", Tenant)], provider));
  }

  [Fact]
  public void FindRejection_AllowedTenant_IsAccepted()
  {
    Assert.Null(TokenRules.FindRejection(EntraClaims(Tenant.ToUpperInvariant()), EntraProvider()));
  }

  [Fact]
  public void FindRejection_OtherTenant_IsRefused()
  {
    List<Claim> claims = EntraClaims("0dd00000-0000-4000-8000-000000000000");

    Assert.Equal("The token's tenant is not allowed.", TokenRules.FindRejection(claims, EntraProvider()));
  }

  [Fact]
  public void FindRejection_NoTenantWhenAnAllowlistIsSet_IsRefused()
  {
    IdentityProviderOptions provider = Provider();
    provider.AllowedTenants = [Tenant];

    Assert.Equal("The token's tenant is not allowed.", TokenRules.FindRejection([new Claim("sub", "abc")], provider));
  }

  [Fact]
  public void FindRejection_HasGroups_IsRefusedAsOverage()
  {
    List<Claim> claims = [new Claim("sub", "abc"), new Claim("hasgroups", "true")];

    Assert.Contains("group overage", TokenRules.FindRejection(claims, Provider()));
  }

  [Theory]
  [InlineData("""{"groups":"src1"}""")]
  [InlineData("""["groups"]""")]
  [InlineData("not json")]
  public void FindRejection_ClaimNamesListingGroupsOrUnreadable_IsRefusedAsOverage(string claimNames)
  {
    List<Claim> claims = [new Claim("sub", "abc"), new Claim("_claim_names", claimNames)];

    Assert.Contains("group overage", TokenRules.FindRejection(claims, Provider()));
  }

  [Fact]
  public void FindRejection_ClaimNamesForAnotherClaim_IsAccepted()
  {
    List<Claim> claims = [new Claim("sub", "abc"), new Claim("_claim_names", """{"roles":"src1"}""")];

    Assert.Null(TokenRules.FindRejection(claims, Provider()));
  }

  [Fact]
  public void FindRejection_HasGroupsFalse_IsAccepted()
  {
    Assert.Null(TokenRules.FindRejection([new Claim("sub", "abc"), new Claim("hasgroups", "false")], Provider()));
  }

  [Fact]
  public void FindSubject_DefaultClaim_IsTheSub()
  {
    Assert.Equal("abc", TokenRules.FindSubject([new Claim("sub", " abc "), new Claim("oid", ObjectId)], Provider()));
  }

  [Fact]
  public void FindSubject_TwoClaims_JoinsTenantAndObjectId()
  {
    Assert.Equal(Tenant + "/" + ObjectId, TokenRules.FindSubject(EntraClaims(Tenant), EntraProvider()));
  }

  [Fact]
  public void FindSubject_OneOfTwoClaimsMissing_IsNull()
  {
    Assert.Null(TokenRules.FindSubject([new Claim("tid", Tenant), new Claim("sub", "abc")], EntraProvider()));
  }

  [Theory]
  [InlineData("import", true)]
  [InlineData("IMPORT", false)]
  [InlineData("scrinium-dev", false)]
  public void IsService_ClientId_IsAServiceOnlyWhenListedExactly(string clientId, bool expected)
  {
    IdentityProviderOptions provider = Provider();
    provider.ServiceClients = ["import"];

    Assert.Equal(expected, TokenRules.IsService([new Claim("sub", "abc"), new Claim("azp", clientId)], provider));
  }

  [Fact]
  public void IsService_NoClientId_IsFalse()
  {
    IdentityProviderOptions provider = Provider();
    provider.ServiceClients = ["import"];

    Assert.False(TokenRules.IsService([new Claim("sub", "abc")], provider));
  }

  [Fact]
  public void FindGroupIds_RepeatedAndBlankValues_AreDistinctAndTrimmedInTokenOrder()
  {
    List<Claim> claims = [new Claim("groups", "b"), new Claim("groups", " a "), new Claim("groups", ""), new Claim("groups", "b"), new Claim("other", "c")];

    Assert.Equal(["b", "a"], TokenRules.FindGroupIds(claims, Provider()));
  }

  [Fact]
  public void FindGroupIds_ConfiguredClaim_IsRead()
  {
    IdentityProviderOptions provider = Provider();
    provider.GroupsClaim = "member_of";

    Assert.Equal(["x"], TokenRules.FindGroupIds([new Claim("groups", "a"), new Claim("member_of", "x")], provider));
  }

  [Fact]
  public void FindRejection_NullArguments_Throw()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => TokenRules.FindRejection(null!, Provider()));
    Assert.Throws<ArgumentNullException>(() => TokenRules.FindRejection([], null!));
  }

  private static IdentityProviderOptions Provider() => new()
  {
    Name = "test",
    Issuer = "https://idp.example.test/realms/scrinium",
    Audience = "scrinium-api",
  };

  private static IdentityProviderOptions EntraProvider() => new()
  {
    Name = "entra",
    Issuer = "https://login.example.test/" + Tenant + "/v2.0",
    Audience = "api://scrinium",
    SubjectClaims = ["tid", "oid"],
    AllowedTenants = [Tenant],
  };

  private static List<Claim> EntraClaims(string tenant) => [new Claim("tid", tenant), new Claim("oid", ObjectId)];
}