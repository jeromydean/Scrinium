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

  private static ClaimsPrincipal Authenticated(params Claim[] claims) =>
    new(new ClaimsIdentity(claims, authenticationType: "Test"));
}