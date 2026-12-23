using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class AccessTagGrantTests
{
  private static readonly Identity GrantId = Identity.FromGuid(new Guid("9a000000-0000-4000-8000-000000000001"));
  private static readonly Identity TagId = Identity.FromGuid(new Guid("7a900000-0000-4000-8000-000000000001"));
  private static readonly DateTimeOffset At = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public void Create_GroupAndWrite_StartsAtVersionOne()
  {
    AccessTagGrant grant = AccessTagGrant.Create(GrantId, TagId, TestPrincipals.StaffToken, AccessLevel.Write, true, At, TestPrincipals.Alice);

    Assert.Equal((GrantId, TagId, TestPrincipals.StaffToken, AccessLevel.Write, true, 1L, (DateTimeOffset?)null), (grant.Id, grant.TagId, grant.GroupToken, grant.Level, grant.KeepReadAfterHandOff, grant.Version, grant.ChangedAt));
  }

  [Fact]
  public void Create_UserOrManage_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => AccessTagGrant.Create(GrantId, TagId, TestPrincipals.AliceToken, AccessLevel.Read, false, At, TestPrincipals.Alice));
    Assert.Throws<ArgumentException>(() => AccessTagGrant.Create(GrantId, TagId, TestPrincipals.StaffToken, AccessLevel.Manage, false, At, TestPrincipals.Alice));
  }

  [Fact]
  public void Change_NewLevel_BumpsTheVersionAndRecordsWho()
  {
    AccessTagGrant grant = AccessTagGrant.Create(GrantId, TagId, TestPrincipals.StaffToken, AccessLevel.Write, false, At, TestPrincipals.Alice);

    bool changed = grant.Change(AccessLevel.Read, false, At.AddHours(1), TestPrincipals.Bob);

    Assert.True(changed);
    Assert.Equal((AccessLevel.Read, 2L, (DateTimeOffset?)At.AddHours(1), (Identity?)TestPrincipals.Bob), (grant.Level, grant.Version, grant.ChangedAt, grant.ChangedBy));
  }

  [Fact]
  public void Change_SameValues_ChangesNothing()
  {
    AccessTagGrant grant = AccessTagGrant.Create(GrantId, TagId, TestPrincipals.StaffToken, AccessLevel.Write, true, At, TestPrincipals.Alice);

    Assert.False(grant.Change(AccessLevel.Write, true, At.AddHours(1), TestPrincipals.Bob));
    Assert.Equal(1, grant.Version);
  }

  [Fact]
  public void DelegationEntry_UserToken_ThrowsArgumentException()
  {
    Assert.Equal(AccessTagRight.Remove, AccessTagDelegationEntry.Create(TagId, TestPrincipals.StaffToken, AccessTagRight.Remove).Right);
    Assert.Throws<ArgumentException>(() => AccessTagDelegationEntry.Create(TagId, TestPrincipals.AliceToken, AccessTagRight.Add));
  }
}
