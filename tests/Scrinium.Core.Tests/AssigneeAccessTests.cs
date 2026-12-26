using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

// WORK-1: who can be assigned, and whether they may be able to open the document.
public sealed class AssigneeAccessTests
{
  private static readonly Identity Group = Identity.FromGuid(new Guid("57aff000-0000-4000-8000-000000000009"));

  [Theory]
  [InlineData(PrincipalKind.User, true)]
  [InlineData(PrincipalKind.Group, true)]
  [InlineData(PrincipalKind.Role, false)]
  [InlineData(PrincipalKind.Service, false)]
  public void CanBeAssigned_Kind_OnlyUsersAndGroups(PrincipalKind kind, bool expected) => Assert.Equal(expected, AssigneeAccess.CanBeAssigned(kind));

  [Fact]
  public void MayOpen_User_ByTheirOwnTokenOrAGroups()
  {
    Principal alice = Principal.Create(TestPrincipals.Alice, PrincipalKind.User, "https://idp.test", "alice", "Alice", null, DateTimeOffset.UnixEpoch);

    Assert.True(AssigneeAccess.MayOpen([PrincipalTokens.ForUser(alice.Id)], alice, []));
    Assert.True(AssigneeAccess.MayOpen([PrincipalTokens.ForGroup(Group)], alice, [Group]));
    Assert.False(AssigneeAccess.MayOpen([PrincipalTokens.ForGroup(Group)], alice, []));
    Assert.False(AssigneeAccess.MayOpen([], alice, [Group]));
  }

  [Fact]
  public void MayOpen_Group_ByItsOwnTokenOnly()
  {
    Principal group = Principal.Create(Group, PrincipalKind.Group, "https://idp.test", "g", "Finance", null, DateTimeOffset.UnixEpoch);

    Assert.True(AssigneeAccess.MayOpen([PrincipalTokens.ForGroup(Group)], group, []));
    Assert.False(AssigneeAccess.MayOpen([PrincipalTokens.ForUser(TestPrincipals.Alice)], group, []));
  }
}