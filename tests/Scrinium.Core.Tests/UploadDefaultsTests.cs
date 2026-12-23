using Scrinium.Core.Security;

namespace Scrinium.Core.Tests;

public sealed class UploadDefaultsTests
{
  [Fact]
  public void For_WithADefaultGroup_GivesTheUploaderManageAndTheGroupRead()
  {
    Assert.Equal(
      [new AccessEntry(TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.UploadDefault), new AccessEntry(TestPrincipals.StaffToken, AccessLevel.Read, AclSource.UploadDefault)],
      UploadDefaults.For(TestPrincipals.Alice, TestPrincipals.Staff));
  }

  [Fact]
  public void For_WithoutADefaultGroup_GivesOnlyTheUploaderManage()
  {
    Assert.Equal([new AccessEntry(TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.UploadDefault)], UploadDefaults.For(TestPrincipals.Alice, null));
  }

  [Fact]
  public void ForService_Group_GivesOnlyTheGroupRead()
  {
    Assert.Equal([new AccessEntry(TestPrincipals.StaffToken, AccessLevel.Read, AclSource.UploadDefault)], UploadDefaults.ForService(TestPrincipals.Staff));
  }

  [Fact]
  public void For_NullUploader_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => UploadDefaults.For(null!, TestPrincipals.Staff)); // The null is the case under test.
  }

  [Fact]
  public void ForService_NullGroup_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => UploadDefaults.ForService(null!)); // The null is the case under test.
  }
}