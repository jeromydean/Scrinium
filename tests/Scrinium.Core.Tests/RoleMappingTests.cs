using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class RoleMappingTests
{
  private static readonly Identity Id = Identity.FromGuid(new Guid("70e00000-0000-4000-8000-000000000001"));
  private static readonly Identity Role = Identity.FromGuid(new Guid("70e00000-0000-4000-8000-000000000002"));
  private static readonly DateTimeOffset At = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public void Create_AdminMappingWithCreator_KeepsEveryField()
  {
    RoleMapping mapping = RoleMapping.Create(Id, Role, TestPrincipals.Staff, RoleMappingSource.Admin, At, TestPrincipals.Alice);

    Assert.Equal((Id, Role, TestPrincipals.Staff, RoleMappingSource.Admin, At, (Identity?)TestPrincipals.Alice), (mapping.Id, mapping.RoleId, mapping.PrincipalId, mapping.Source, mapping.CreatedAt, mapping.CreatedBy));
  }

  [Fact]
  public void Create_ConfigurationMappingWithoutCreator_HasNoCreator()
  {
    RoleMapping mapping = RoleMapping.Create(Id, Role, TestPrincipals.Staff, RoleMappingSource.Configuration, At, null);

    Assert.Null(mapping.CreatedBy);
  }

  [Fact]
  public void Create_AdminMappingWithoutCreator_Throws()
  {
    Assert.Throws<ArgumentException>(() => RoleMapping.Create(Id, Role, TestPrincipals.Staff, RoleMappingSource.Admin, At, null));
  }

  [Fact]
  public void Create_ConfigurationMappingWithCreator_Throws()
  {
    Assert.Throws<ArgumentException>(() => RoleMapping.Create(Id, Role, TestPrincipals.Staff, RoleMappingSource.Configuration, At, TestPrincipals.Alice));
  }
}