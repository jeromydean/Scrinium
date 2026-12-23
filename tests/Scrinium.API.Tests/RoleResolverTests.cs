using Moq;
using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Tests;

public sealed class RoleResolverTests
{
  private static readonly Identity UserRole = Id(1);
  private static readonly Identity ContributorRole = Id(2);
  private static readonly Identity SystemAdminRole = Id(3);
  private static readonly Identity ImportRole = Id(5);
  private static readonly Identity Service = Id(9);

  private readonly Mock<IRoleMappingRepository> _mappings = new();
  private readonly AccessDirectory _directory = new();
  private readonly RoleResolver _resolver;

  public RoleResolverTests()
  {
    _directory.Set(
      new Dictionary<Identity, string>
      {
        [UserRole] = DefaultRoles.User.Key,
        [ContributorRole] = DefaultRoles.Contributor.Key,
        [SystemAdminRole] = DefaultRoles.SystemAdministrator.Key,
        [ImportRole] = DefaultRoles.ImportService.Key,
      },
      null,
      new Dictionary<Identity, Identity>());
    _resolver = new RoleResolver(_mappings.Object, _directory);
  }

  [Fact]
  public async Task ResolveAsync_PersonWithMappedGroups_GetsUserPlusTheGroupsRolesAndTheirPermissions()
  {
    _mappings
      .Setup(m => m.GetRoleIdsAsync(It.Is<IReadOnlyCollection<Identity>>(ids => ids.SequenceEqual(new[] { TestPrincipals.Staff })), It.IsAny<CancellationToken>()))
      .ReturnsAsync([ContributorRole, SystemAdminRole]);

    RoleSet roles = await _resolver.ResolveAsync(TestPrincipals.Alice, PrincipalKind.User, [TestPrincipals.Staff], TestContext.Current.CancellationToken);

    Assert.Equal([UserRole, ContributorRole, SystemAdminRole], roles.RoleIds);
    Assert.Equal(
      new[] { Permissions.DocumentsUpload, Permissions.SystemHealth, Permissions.SystemMaintain, Permissions.UploadsRetryAll, Permissions.UploadsViewAll }.Order(StringComparer.Ordinal),
      roles.Permissions.Order(StringComparer.Ordinal));
  }

  [Fact]
  public async Task ResolveAsync_PersonWithoutGroups_GetsOnlyUserAndNoPermission()
  {
    _mappings.Setup(m => m.GetRoleIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

    RoleSet roles = await _resolver.ResolveAsync(TestPrincipals.Alice, PrincipalKind.User, [], TestContext.Current.CancellationToken);

    Assert.Equal([UserRole], roles.RoleIds);
    Assert.Empty(roles.Permissions);
  }

  [Fact]
  public async Task ResolveAsync_Service_GetsTheRolesMappedToItselfWithoutUser()
  {
    _mappings
      .Setup(m => m.GetRoleIdsAsync(It.Is<IReadOnlyCollection<Identity>>(ids => ids.SequenceEqual(new[] { Service })), It.IsAny<CancellationToken>()))
      .ReturnsAsync([ImportRole, UserRole]);

    RoleSet roles = await _resolver.ResolveAsync(Service, PrincipalKind.Service, [TestPrincipals.Staff], TestContext.Current.CancellationToken);

    Assert.Equal([ImportRole], roles.RoleIds);
    Assert.Equal([Permissions.UploadsService], roles.Permissions);
  }

  [Fact]
  public async Task ResolveAsync_SameRoleFromTwoGroups_ListsItOnce()
  {
    _mappings.Setup(m => m.GetRoleIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>())).ReturnsAsync([ContributorRole, ContributorRole]);

    RoleSet roles = await _resolver.ResolveAsync(TestPrincipals.Alice, PrincipalKind.User, [TestPrincipals.Staff, TestPrincipals.Bob], TestContext.Current.CancellationToken);

    Assert.Equal([UserRole, ContributorRole], roles.RoleIds);
  }

  [Fact]
  public async Task ResolveAsync_NullGroups_Throws()
  {
    // null! deliberately violates the contract to test the guard clause.
    await Assert.ThrowsAsync<ArgumentNullException>(() => _resolver.ResolveAsync(TestPrincipals.Alice, PrincipalKind.User, null!, TestContext.Current.CancellationToken));
  }

  private static Identity Id(int n) => Identity.FromGuid(new Guid($"00000000-0000-4000-8000-0000000000{n:D2}"));
}