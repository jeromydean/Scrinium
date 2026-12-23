using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class PrincipalTokensTests
{
  private static readonly Identity Id = Identity.FromGuid(new Guid("0123abcd-0000-4000-8000-0000000000ef"));

  [Fact]
  public void ForUserGroupAndRole_Id_PrefixTheGuidWithoutDashes()
  {
    Assert.Equal("u_0123abcd0000400080000000000000ef", PrincipalTokens.ForUser(Id));
    Assert.Equal("g_0123abcd0000400080000000000000ef", PrincipalTokens.ForGroup(Id));
    Assert.Equal("r_0123abcd0000400080000000000000ef", PrincipalTokens.ForRole(Id));
  }

  [Theory]
  [InlineData(PrincipalKind.User, "u_")]
  [InlineData(PrincipalKind.Group, "g_")]
  [InlineData(PrincipalKind.Role, "r_")]
  public void For_KindOnAnAcl_UsesItsPrefix(PrincipalKind kind, string prefix)
  {
    Assert.Equal(prefix + "0123abcd0000400080000000000000ef", PrincipalTokens.For(kind, Id));
  }

  [Fact]
  public void For_Service_IsNull()
  {
    Assert.Null(PrincipalTokens.For(PrincipalKind.Service, Id));
  }

  [Fact]
  public void ForUser_Null_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => PrincipalTokens.ForUser(null!));
  }

  [Theory]
  [InlineData(PrincipalKind.User)]
  [InlineData(PrincipalKind.Group)]
  [InlineData(PrincipalKind.Role)]
  public void TryParse_TokenItBuilt_GivesBackTheKindAndId(PrincipalKind kind)
  {
    string token = PrincipalTokens.For(kind, Id)!;

    Assert.True(PrincipalTokens.TryParse(token, out PrincipalKind parsedKind, out Identity parsedId));
    Assert.Equal((kind, Id), (parsedKind, parsedId));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("user_abc")]
  [InlineData("x_0123abcd0000400080000000000000ef")]
  [InlineData("u_0123abcd-0000-4000-8000-0000000000ef")]
  [InlineData("u_0123abcd000040008000000000000zzz")]
  public void TryParse_NotAnInternalToken_IsFalse(string? token)
  {
    Assert.False(PrincipalTokens.TryParse(token, out _, out _));
  }

  [Fact]
  public void Normalize_BlankAndDuplicateTokens_AreRemovedInOrder()
  {
    Assert.Equal(["u_1", "g_2"], PrincipalTokens.Normalize(["u_1", " ", "g_2", "u_1", ""]));
  }

  [Fact]
  public void Normalize_Empty_ReturnsEmpty()
  {
    Assert.Empty(PrincipalTokens.Normalize([]));
  }

  [Theory]
  [InlineData("u_1,g_2", "g_2", true)]
  [InlineData("u_1", "u_2", false)]
  [InlineData("u_1", "U_1", false)]
  [InlineData("", "u_1", false)]
  [InlineData("u_1", "", false)]
  public void Grants_AllowedAndCallerTokens_IsTrueOnlyForAnExactMatch(string allowed, string caller, bool expected)
  {
    string[] allowedTokens = allowed.Length == 0 ? [] : allowed.Split(',');
    string[] callerTokens = caller.Length == 0 ? [] : caller.Split(',');

    Assert.Equal(expected, PrincipalTokens.Grants(allowedTokens, callerTokens));
  }

  [Fact]
  public void Grants_BlankCallerToken_DoesNotMatchBlankAllowedToken()
  {
    Assert.False(PrincipalTokens.Grants([" "], [" "]));
  }
}