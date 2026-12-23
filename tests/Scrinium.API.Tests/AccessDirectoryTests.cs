using Scrinium.API.Authentication;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Tests;

public sealed class AccessDirectoryTests
{
  private static readonly Identity UserRole = Identity.FromGuid(new Guid("d1000000-0000-4000-8000-000000000001"));
  private static readonly Identity ContributorRole = Identity.FromGuid(new Guid("d1000000-0000-4000-8000-000000000002"));
  private static readonly Identity Service = Identity.FromGuid(new Guid("d1000000-0000-4000-8000-000000000003"));
  private static readonly Identity OtherService = Identity.FromGuid(new Guid("d1000000-0000-4000-8000-000000000004"));
  private static readonly Identity Imports = Identity.FromGuid(new Guid("d1000000-0000-4000-8000-000000000005"));

  [Fact]
  public void Set_RolesAndDefaults_AnswersEachLookup()
  {
    AccessDirectory directory = Filled(TestPrincipals.Staff);

    Assert.True(directory.IsReady);
    Assert.Equal(UserRole, directory.UserRoleId);
    Assert.Equal(TestPrincipals.Staff, directory.DefaultGroupId);
    Assert.Equal("contributor", directory.RoleKeyOf(ContributorRole));
    Assert.Null(directory.RoleKeyOf(Service));
    Assert.Equal(ContributorRole, directory.RoleIdOf(DefaultRoles.Contributor));
  }

  [Fact]
  public void DefaultGroupFor_ServiceWithItsOwnDefault_ReturnsItsOwn()
  {
    Assert.Equal(Imports, Filled(TestPrincipals.Staff).DefaultGroupFor(Service));
  }

  [Fact]
  public void DefaultGroupFor_ServiceWithoutItsOwn_FallsBackToTheSystemDefault()
  {
    Assert.Equal(TestPrincipals.Staff, Filled(TestPrincipals.Staff).DefaultGroupFor(OtherService));
  }

  [Fact]
  public void DefaultGroupFor_NeitherConfigured_ReturnsNull()
  {
    Assert.Null(Filled(null).DefaultGroupFor(OtherService));
  }

  [Fact]
  public void RoleIdOf_RoleWithoutPrincipal_Throws()
  {
    Assert.Throws<ArgumentException>(() => Filled(null).RoleIdOf(DefaultRoles.ImportService));
  }

  [Fact]
  public void UserRoleId_BeforeSet_ThrowsAndIsNotReady()
  {
    AccessDirectory directory = new();

    Assert.False(directory.IsReady);
    Assert.Throws<InvalidOperationException>(() => directory.UserRoleId);
  }

  [Fact]
  public void Set_WithoutTheUserRole_Throws()
  {
    AccessDirectory directory = new();

    Assert.Throws<ArgumentException>(() => directory.Set(new Dictionary<Identity, string> { [ContributorRole] = "contributor" }, null, new Dictionary<Identity, Identity>()));
  }

  private static AccessDirectory Filled(Identity? defaultGroup)
  {
    AccessDirectory directory = new();
    directory.Set(
      new Dictionary<Identity, string> { [UserRole] = DefaultRoles.User.Key, [ContributorRole] = DefaultRoles.Contributor.Key },
      defaultGroup,
      new Dictionary<Identity, Identity> { [Service] = Imports });
    return directory;
  }
}