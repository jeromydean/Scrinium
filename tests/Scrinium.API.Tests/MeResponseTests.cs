using Moq;
using Scrinium.API.Endpoints;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Tests;

// UI-33: the pure mapping behind GET /api/me.
public sealed class MeResponseTests
{
  private const string Issuer = "https://idp.example.test/realms/scrinium";

  private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
  private static readonly Identity UserRole = NewId();
  private static readonly Identity ContributorRole = NewId();
  private static readonly Identity AdminRole = NewId();
  private static readonly Principal Alice = Principal.Create(TestPrincipals.Alice, PrincipalKind.User, Issuer, "alice", "Alice", "alice@example.test", Now);
  private static readonly Principal Zebra = Group("Zebra");
  private static readonly Principal Apple = Group("apple");
  private static readonly Principal Others = Group("others");

  [Fact]
  public void From_RoleGivenByTwoGroups_ListsBothSorted()
  {
    MeResponse me = From(Caller([Zebra, Apple], UserRole, ContributorRole), [Alice, Zebra, Apple], [Map(ContributorRole, Zebra), Map(ContributorRole, Apple)]);

    Assert.Equal(["apple", "Zebra"], me.Roles.Single(r => r.Key == "contributor").Through);
    Assert.Equal(["apple", "Zebra"], me.Groups.Select(g => g.Name));
  }

  [Fact]
  public void From_GroupTheCallerIsNotIn_IsNeverNamed()
  {
    MeResponse me = From(Caller([Apple], UserRole, ContributorRole), [Alice, Apple, Others], [Map(ContributorRole, Apple), Map(ContributorRole, Others)]);

    Assert.Equal(["apple"], me.Roles.Single(r => r.Key == "contributor").Through);
    Assert.Equal(["apple"], me.Groups.Select(g => g.Name));
  }

  [Fact]
  public void From_MappingAddedAfterTheTokenWasResolved_DoesNotListTheRoleYet()
  {
    MeResponse me = From(Caller([Apple], UserRole), [Alice, Apple], [Map(ContributorRole, Apple)]);

    Assert.Equal(["user"], me.Roles.Select(r => r.Key));
  }

  [Fact]
  public void From_SeveralRoles_KeepsTheOrderOfDefaultRoles()
  {
    MeResponse me = From(Caller([Apple], AdminRole, ContributorRole, UserRole), [Alice, Apple], []);

    Assert.Equal(["user", "contributor", "system-admin"], me.Roles.Select(r => r.Key));
    Assert.All(me.Roles, r => Assert.Empty(r.Through));
  }

  [Fact]
  public void From_GroupsWithTheSameName_AreOrderedById()
  {
    Principal[] twins = [Group("twin"), Group("twin")];

    MeResponse me = From(Caller(twins, UserRole), [Alice, .. twins], []);

    Assert.Equal(twins.Select(t => t.Id.Value).Order(), me.Groups.Select(g => g.Id));
  }

  [Fact]
  public void From_Caller_CopiesEmailProviderAndTime()
  {
    MeResponse me = From(Caller([], UserRole), [Alice], []);

    Assert.Equal((TestPrincipals.Alice.Value, "Alice", "alice@example.test", "keycloak", Now), (me.PrincipalId, me.DisplayName, me.Email, me.Provider, me.AccessCheckedAt));
  }

  [Fact]
  public void From_NullArguments_ThrowsArgumentNullException()
  {
    ICurrentPrincipal caller = Caller([], UserRole);

    Assert.Throws<ArgumentNullException>(() => MeResponse.From(null!, [], [], KeyOf, null)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => MeResponse.From(caller, null!, [], KeyOf, null)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => MeResponse.From(caller, [], null!, KeyOf, null)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => MeResponse.From(caller, [], [], null!, null)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => MeResponse.GroupIdsOf(null!)); // null! tests the guard.
  }

  private static MeResponse From(ICurrentPrincipal caller, IReadOnlyCollection<Principal> principals, IReadOnlyCollection<RoleMapping> mappings) =>
    MeResponse.From(caller, principals, mappings, KeyOf, "keycloak");

  private static string? KeyOf(Identity roleId) =>
    roleId == UserRole ? "user" : roleId == ContributorRole ? "contributor" : roleId == AdminRole ? "system-admin" : null;

  private static ICurrentPrincipal Caller(IReadOnlyList<Principal> groups, params Identity[] roles)
  {
    Mock<ICurrentPrincipal> caller = new();
    caller.Setup(c => c.PrincipalId).Returns(TestPrincipals.Alice);
    caller.Setup(c => c.Tokens).Returns([TestPrincipals.AliceToken, .. groups.Select(g => PrincipalTokens.ForGroup(g.Id)), .. roles.Select(PrincipalTokens.ForRole)]);
    caller.Setup(c => c.Permissions).Returns(new HashSet<string>());
    caller.Setup(c => c.ResolvedAt).Returns(Now);
    return caller.Object;
  }

  private static Identity NewId() => Identity.FromGuid(Guid.NewGuid());

  private static Principal Group(string name) => Principal.Create(NewId(), PrincipalKind.Group, Issuer, Guid.NewGuid().ToString(), name, null, Now);

  private static RoleMapping Map(Identity roleId, Principal group) =>
    RoleMapping.Create(NewId(), roleId, group.Id, RoleMappingSource.Configuration, Now, null);
}