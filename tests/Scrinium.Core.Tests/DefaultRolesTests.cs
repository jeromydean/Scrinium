using Scrinium.Core.Security;

namespace Scrinium.Core.Tests;

public sealed class DefaultRolesTests
{
  [Fact]
  public void All_EveryRole_HasADistinctKeyAndOnlyCatalogPermissions()
  {
    Assert.Equal(DefaultRoles.All.Count, DefaultRoles.All.Select(r => r.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    Assert.All(DefaultRoles.All, r => Assert.Subset(Permissions.All.ToHashSet(StringComparer.Ordinal), r.Permissions.ToHashSet(StringComparer.Ordinal)));
  }

  [Fact]
  public void All_Roles_HaveTheSpecifiedPermissions()
  {
    Assert.Empty(DefaultRoles.User.Permissions);
    Assert.Equal([Permissions.DocumentsUpload], DefaultRoles.Contributor.Permissions.Order(StringComparer.Ordinal));
    Assert.Equal(
      new[] { Permissions.SystemHealth, Permissions.SystemMaintain, Permissions.UploadsRetryAll, Permissions.UploadsViewAll }.Order(StringComparer.Ordinal),
      DefaultRoles.SystemAdministrator.Permissions.Order(StringComparer.Ordinal));
    Assert.Equal(
      new[] { Permissions.AccessManageAny, Permissions.AccessTagsManage, Permissions.RolesManage }.Order(StringComparer.Ordinal),
      DefaultRoles.AccessAdministrator.Permissions.Order(StringComparer.Ordinal));
    Assert.Equal([Permissions.UploadsService], DefaultRoles.ImportService.Permissions.Order(StringComparer.Ordinal));
    Assert.Equal([Permissions.MetadataManage], DefaultRoles.RecordsManager.Permissions.Order(StringComparer.Ordinal));
  }

  [Fact]
  public void All_MetadataManage_IsHeldByTheRecordsManagerOnly()
  {
    Assert.Equal([DefaultRoles.RecordsManager], DefaultRoles.All.Where(r => r.Permissions.Contains(Permissions.MetadataManage)));
  }

  [Fact]
  public void All_AccessTagsManage_IsHeldByTheAccessAdministratorOnly()
  {
    Assert.Equal([DefaultRoles.AccessAdministrator], DefaultRoles.All.Where(r => r.Permissions.Contains(Permissions.AccessTagsManage)));
    Assert.DoesNotContain(Permissions.MetadataManage, DefaultRoles.AccessAdministrator.Permissions);
  }

  [Theory]
  [InlineData("contributor", "contributor")]
  [InlineData("System-Admin", "system-admin")]
  [InlineData(" access-admin ", "access-admin")]
  public void Find_KnownKeyInAnyCase_ReturnsTheRole(string key, string expected)
  {
    Assert.Equal(expected, DefaultRoles.Find(key)?.Key);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("owner")]
  public void Find_UnknownOrMissingKey_ReturnsNull(string? key)
  {
    Assert.Null(DefaultRoles.Find(key));
  }

  [Fact]
  public void PermissionsOf_SeveralRoles_ReturnsTheUnionWithoutDuplicates()
  {
    IReadOnlySet<string> permissions = DefaultRoles.PermissionsOf(["user", "contributor", "system-admin", "access-admin", "contributor"]);

    Assert.Equal(
      new[] { Permissions.AccessManageAny, Permissions.AccessTagsManage, Permissions.DocumentsUpload, Permissions.RolesManage, Permissions.SystemHealth, Permissions.SystemMaintain, Permissions.UploadsRetryAll, Permissions.UploadsViewAll }.Order(StringComparer.Ordinal),
      permissions.Order(StringComparer.Ordinal));
  }

  [Fact]
  public void PermissionsOf_NoRolesOrUnknownOnes_ReturnsEmpty()
  {
    Assert.Empty(DefaultRoles.PermissionsOf([]));
    Assert.Empty(DefaultRoles.PermissionsOf(["owner"]));
  }

  [Fact]
  public void PermissionsOf_Null_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => DefaultRoles.PermissionsOf(null!)); // The null is the case under test.
  }
}