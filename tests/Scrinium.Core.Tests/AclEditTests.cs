using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class AclEditTests
{
  private static readonly AccessEntry AliceManage = new(TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.UploadDefault);
  private static readonly AccessEntry StaffRead = new(TestPrincipals.StaffToken, AccessLevel.Read, AclSource.UploadDefault);
  private static readonly AccessEntry BobWrite = new(TestPrincipals.BobToken, AccessLevel.Write, AclSource.Person);
  private static readonly Identity CodingTag = Identity.FromGuid(Guid.Parse("00000000-0000-0000-0000-0000000000c1"));
  private static readonly Identity CodingGrant = Identity.FromGuid(Guid.Parse("00000000-0000-0000-0000-0000000000a1"));
  private static readonly Identity AuditGrant = Identity.FromGuid(Guid.Parse("00000000-0000-0000-0000-0000000000a2"));
  private static readonly AccessEntry StaffWriteFromTag = new(TestPrincipals.StaffToken, AccessLevel.Write, AclSource.TagGrant, CodingGrant, CodingTag);
  private static readonly AccessEntry StaffHandOff = new(TestPrincipals.StaffToken, AccessLevel.Read, AclSource.TagHandOff, AuditGrant, CodingTag);

  [Fact]
  public void Apply_EverythingListedUnchanged_KeepsEachEntryAndItsSource()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffRead, BobWrite], [Set(AliceManage), Set(StaffRead), Set(BobWrite)], [], []);

    Assert.Null(result.Error);
    Assert.Equal([AliceManage, StaffRead, BobWrite], result.Entries);
  }

  [Fact]
  public void Apply_PersonEntryNotListed_IsRemoved()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, BobWrite], [Set(AliceManage)], [], []);

    Assert.Equal([AliceManage], result.Entries);
  }

  [Fact]
  public void Apply_OtherSourceNotListed_IsKept()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffRead], [Set(AliceManage)], [], []);

    Assert.Equal([AliceManage, StaffRead], result.Entries);
  }

  [Fact]
  public void Apply_OtherSourceRemovedByToken_IsRemoved()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffRead], [], [TestPrincipals.StaffToken], []);

    Assert.Equal([AliceManage], result.Entries);
  }

  [Fact]
  public void Apply_ListedWithANewLevel_ChangesItAndMakesItThePersons()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffRead], [Set(AliceManage), new AclEditRequestEntry(TestPrincipals.StaffToken, AccessLevel.Write)], [], []);

    Assert.Equal([AliceManage, new AccessEntry(TestPrincipals.StaffToken, AccessLevel.Write, AclSource.Person)], result.Entries);
  }

  [Fact]
  public void Apply_NewToken_IsAddedAsThePersons()
  {
    AclEditResult result = AclEdit.Apply([AliceManage], [Set(AliceManage), new AclEditRequestEntry(TestPrincipals.CarolToken, AccessLevel.Read)], [], []);

    Assert.Equal([AliceManage, new AccessEntry(TestPrincipals.CarolToken, AccessLevel.Read, AclSource.Person)], result.Entries);
  }

  [Fact]
  public void Apply_LastManageRemoved_IsRefused()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffRead], [], [TestPrincipals.AliceToken], []);

    Assert.Equal((AclEditError.LastManage, 0), (result.Error, result.Entries.Count));
  }

  [Fact]
  public void Apply_LastManageLowered_IsRefused()
  {
    AclEditResult result = AclEdit.Apply([AliceManage], [new AclEditRequestEntry(TestPrincipals.AliceToken, AccessLevel.Read)], [], []);

    Assert.Equal(AclEditError.LastManage, result.Error);
  }

  [Fact]
  public void Apply_ManageHandedToSomeoneElse_IsAllowed()
  {
    AclEditResult result = AclEdit.Apply([AliceManage], [new AclEditRequestEntry(TestPrincipals.BobToken, AccessLevel.Manage)], [TestPrincipals.AliceToken], []);

    Assert.Null(result.Error);
    Assert.Equal([new AccessEntry(TestPrincipals.BobToken, AccessLevel.Manage, AclSource.Person)], result.Entries);
  }

  [Fact]
  public void Apply_BundleThatNeverHadManage_MayStayWithout()
  {
    AclEditResult result = AclEdit.Apply([StaffRead], [new AclEditRequestEntry(TestPrincipals.CarolToken, AccessLevel.Write)], [], []);

    Assert.Null(result.Error);
    Assert.Equal(2, result.Entries.Count);
  }

  [Fact]
  public void Apply_TokenListedTwice_IsRefused()
  {
    AclEditResult result = AclEdit.Apply([AliceManage], [Set(AliceManage), new AclEditRequestEntry(TestPrincipals.AliceToken, AccessLevel.Read)], [], []);

    Assert.Equal(AclEditError.ListedTwice, result.Error);
  }

  [Fact]
  public void Apply_TokenListedAndRemoved_IsRefused()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffRead], [Set(AliceManage), Set(StaffRead)], [TestPrincipals.StaffToken], []);

    Assert.Equal(AclEditError.ListedAndRemoved, result.Error);
  }

  [Fact]
  public void Apply_TagRowsNotListed_AreKeptUnchanged()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffWriteFromTag, StaffHandOff], [Set(AliceManage)], [], []);

    Assert.Null(result.Error);
    Assert.Equal([AliceManage, StaffWriteFromTag, StaffHandOff], result.Entries);
  }

  [Fact]
  public void Apply_TokenWithTagRowListed_SetsOnlyItsDirectRow()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffWriteFromTag], [Set(AliceManage), new AclEditRequestEntry(TestPrincipals.StaffToken, AccessLevel.Read)], [], []);

    Assert.Equal([AliceManage, StaffWriteFromTag, new AccessEntry(TestPrincipals.StaffToken, AccessLevel.Read, AclSource.Person)], result.Entries);
  }

  [Fact]
  public void Apply_DirectRowRemovedBesideATagRow_RemovesOnlyTheDirectRow()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffRead, StaffWriteFromTag], [], [TestPrincipals.StaffToken], []);

    Assert.Equal([AliceManage, StaffWriteFromTag], result.Entries);
  }

  [Fact]
  public void Apply_TokenOnlyATagGivesRemoved_IsRefusedFromTag()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffWriteFromTag], [], [TestPrincipals.StaffToken], []);

    Assert.Equal((AclEditError.FromTag, CodingTag, 0), (result.Error, result.TagId, result.Entries.Count));
  }

  [Fact]
  public void Apply_TagGrantRowRemovedByGrant_IsRefusedFromTag()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffWriteFromTag], [], [], [CodingGrant]);

    Assert.Equal((AclEditError.FromTag, CodingTag), (result.Error, result.TagId));
  }

  [Fact]
  public void Apply_HandOffRowRemovedByGrant_IsRemoved()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffHandOff], [Set(AliceManage)], [], [AuditGrant]);

    Assert.Null(result.Error);
    Assert.Equal([AliceManage], result.Entries);
  }

  [Fact]
  public void Apply_LastManageWithTagRows_IsStillRefused()
  {
    AclEditResult result = AclEdit.Apply([AliceManage, StaffWriteFromTag], [], [TestPrincipals.AliceToken], []);

    Assert.Equal(AclEditError.LastManage, result.Error);
  }

  [Fact]
  public void Apply_NullArguments_Throw()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => AclEdit.Apply(null!, [], [], []));
    Assert.Throws<ArgumentNullException>(() => AclEdit.Apply([], null!, [], []));
    Assert.Throws<ArgumentNullException>(() => AclEdit.Apply([], [], null!, []));
    Assert.Throws<ArgumentNullException>(() => AclEdit.Apply([], [], [], null!));
  }

  private static AclEditRequestEntry Set(AccessEntry entry) => new(entry.Token, entry.Level);
}