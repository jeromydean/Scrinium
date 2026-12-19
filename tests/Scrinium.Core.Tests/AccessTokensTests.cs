using System.Security.Claims;
using Scrinium.Core.Security;

namespace Scrinium.Core.Tests;

public class AccessTokensTests
{
  [Fact]
  public void FromClaims_AuthenticatedUser_MapsIdRoleAndDepartmentClaims()
  {
    ClaimsPrincipal principal = Authenticated(
      new Claim(ClaimTypes.NameIdentifier, "123"),
      new Claim(ClaimTypes.Role, "admin"),
      new Claim("role", "auditor"),
      new Claim(AccessTokens.DepartmentClaimType, "finance"));

    IReadOnlyList<string> tokens = AccessTokens.FromClaims(principal);

    Assert.Equal(["user_123", "role_admin", "role_auditor", "dept_finance"], tokens);
  }

  [Fact]
  public void FromClaims_UnrelatedClaims_AreIgnored()
  {
    ClaimsPrincipal principal = Authenticated(
      new Claim("iss", "https://idp.example"),
      new Claim("exp", "1700000000"),
      new Claim(ClaimTypes.Email, "someone@example.test"),
      new Claim("sub", "abc"));

    Assert.Equal(["user_abc"], AccessTokens.FromClaims(principal));
  }

  [Fact]
  public void FromClaims_DuplicateAndBlankValues_AreRemoved()
  {
    ClaimsPrincipal principal = Authenticated(
      new Claim(ClaimTypes.Role, "admin"),
      new Claim("role", "admin"),
      new Claim(ClaimTypes.Role, "  "));

    Assert.Equal(["role_admin"], AccessTokens.FromClaims(principal));
  }

  [Fact]
  public void FromClaims_UnauthenticatedUser_ReturnsEmpty()
  {
    ClaimsPrincipal principal = new(new ClaimsIdentity([new Claim(ClaimTypes.Role, "admin")]));

    Assert.Empty(AccessTokens.FromClaims(principal));
  }

  [Fact]
  public void FromClaims_NullPrincipal_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => AccessTokens.FromClaims(null!));
  }

  [Fact]
  public void Normalize_BlankAndDuplicateTokens_AreRemovedInOrder()
  {
    Assert.Equal(["user_1", "role_admin"], AccessTokens.Normalize(["user_1", " ", "role_admin", "user_1", ""]));
  }

  [Fact]
  public void Normalize_Empty_ReturnsEmpty()
  {
    Assert.Empty(AccessTokens.Normalize([]));
  }

  [Theory]
  [InlineData("user_1,role_admin", "role_admin", true)]
  [InlineData("user_1", "user_2", false)]
  [InlineData("user_1", "USER_1", false)]
  [InlineData("", "user_1", false)]
  [InlineData("user_1", "", false)]
  public void Grants_AllowedAndCallerTokens_IsTrueOnlyForAnExactMatch(string allowed, string caller, bool expected)
  {
    string[] allowedTokens = allowed.Length == 0 ? [] : allowed.Split(',');
    string[] callerTokens = caller.Length == 0 ? [] : caller.Split(',');

    Assert.Equal(expected, AccessTokens.Grants(allowedTokens, callerTokens));
  }

  [Fact]
  public void Grants_BlankCallerToken_DoesNotMatchBlankAllowedToken()
  {
    Assert.False(AccessTokens.Grants([" "], [" "]));
  }

  [Theory]
  [InlineData("sub")]
  [InlineData(ClaimTypes.NameIdentifier)]
  public void FindSubject_SubjectClaim_ReturnsItsTrimmedValue(string claimType)
  {
    ClaimsPrincipal principal = Authenticated(new Claim(ClaimTypes.Role, "admin"), new Claim(claimType, " abc "));

    Assert.Equal("abc", AccessTokens.FindSubject(principal));
  }

  [Fact]
  public void FindSubject_BlankThenRealSubject_SkipsTheBlankOne()
  {
    ClaimsPrincipal principal = Authenticated(new Claim("sub", "  "), new Claim(ClaimTypes.NameIdentifier, "abc"));

    Assert.Equal("abc", AccessTokens.FindSubject(principal));
  }

  [Fact]
  public void FindSubject_NoSubjectClaim_ReturnsNull()
  {
    ClaimsPrincipal principal = Authenticated(new Claim(ClaimTypes.Role, "admin"));

    Assert.Null(AccessTokens.FindSubject(principal));
  }

  [Fact]
  public void FindSubject_UnauthenticatedUser_ReturnsNull()
  {
    ClaimsPrincipal principal = new(new ClaimsIdentity([new Claim("sub", "abc")]));

    Assert.Null(AccessTokens.FindSubject(principal));
  }

  [Fact]
  public void FindSubject_NullPrincipal_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => AccessTokens.FindSubject(null!));
  }

  private static ClaimsPrincipal Authenticated(params Claim[] claims) =>
    new(new ClaimsIdentity(claims, authenticationType: "Test"));
}