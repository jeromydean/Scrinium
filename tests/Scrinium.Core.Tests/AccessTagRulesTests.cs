using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class AccessTagRulesTests
{
  [Fact]
  public void ValidateGrants_TwoGroupsReadAndWrite_IsValid()
  {
    Assert.Null(AccessTagRules.ValidateGrants([Grant(TestPrincipals.StaffToken, AccessLevel.Write), Grant(Group(2), AccessLevel.Read)]));
  }

  [Fact]
  public void ValidateGrants_None_IsRefused()
  {
    Assert.Equal(AccessTagRules.NoGrantsMessage, AccessTagRules.ValidateGrants([]));
  }

  [Fact]
  public void ValidateGrants_FiveGroups_IsValidAndSixIsRefused()
  {
    Assert.Null(AccessTagRules.ValidateGrants(Enumerable.Range(1, 5).Select(n => Grant(Group(n), AccessLevel.Read)).ToList()));
    Assert.Equal(AccessTagRules.TooManyGrantsMessage, AccessTagRules.ValidateGrants(Enumerable.Range(1, 6).Select(n => Grant(Group(n), AccessLevel.Read)).ToList()));
  }

  [Fact]
  public void ValidateGrants_SameGroupTwice_IsRefused()
  {
    Assert.Equal(AccessTagRules.DuplicateGroupMessage, AccessTagRules.ValidateGrants([Grant(TestPrincipals.StaffToken, AccessLevel.Read), Grant(TestPrincipals.StaffToken, AccessLevel.Write)]));
  }

  [Theory]
  [InlineData(AccessLevel.Delete)]
  [InlineData(AccessLevel.Manage)]
  public void ValidateGrants_DeleteOrManage_IsRefused(AccessLevel level)
  {
    Assert.Equal(AccessTagRules.LevelMessage, AccessTagRules.ValidateGrants([Grant(TestPrincipals.StaffToken, level)]));
  }

  [Theory]
  [InlineData("user")]
  [InlineData("role")]
  [InlineData("junk")]
  public void ValidateGrants_TokenOtherThanAGroup_IsRefused(string kind)
  {
    string token = kind switch
    {
      "user" => TestPrincipals.AliceToken,
      "role" => PrincipalTokens.ForRole(TestPrincipals.Bob),
      _ => "not-a-token",
    };

    Assert.Equal(AccessTagRules.GroupsOnlyMessage, AccessTagRules.ValidateGrants([Grant(token, AccessLevel.Read)]));
  }

  [Fact]
  public void ValidateDelegation_GroupsOrEmpty_IsValidAndAUserIsRefused()
  {
    Assert.Null(AccessTagRules.ValidateDelegation(AccessTagDelegation.None));
    Assert.Null(AccessTagRules.ValidateDelegation(new AccessTagDelegation([TestPrincipals.StaffToken], [Group(2)])));
    Assert.Equal(AccessTagRules.GroupsOnlyMessage, AccessTagRules.ValidateDelegation(new AccessTagDelegation([], [TestPrincipals.AliceToken])));
  }

  [Fact]
  public void Validate_Null_Throws()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => AccessTagRules.ValidateGrants(null!));
    Assert.Throws<ArgumentNullException>(() => AccessTagRules.ValidateDelegation(null!));
  }

  private static AccessTagGrantSpec Grant(string token, AccessLevel level) => new(token, level, false);

  private static string Group(int n) => PrincipalTokens.ForGroup(Identity.FromGuid(new Guid(n, 0, 0, new byte[8])));
}
