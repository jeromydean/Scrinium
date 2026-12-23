using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class AccessDecisionTests
{
  private static readonly AccessEntry[] Entries =
  [
    new(TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.UploadDefault),
    new(TestPrincipals.StaffToken, AccessLevel.Read, AclSource.UploadDefault),
    new(TestPrincipals.BobToken, AccessLevel.Write, AclSource.Person),
  ];

  [Fact]
  public void LevelFor_SeveralMatchingTokens_ReturnsTheHighest()
  {
    Assert.Equal(AccessLevel.Write, AccessDecision.LevelFor(Entries, [TestPrincipals.StaffToken, TestPrincipals.BobToken]));
  }

  [Fact]
  public void LevelFor_OneMatchingToken_ReturnsItsLevel()
  {
    Assert.Equal(AccessLevel.Read, AccessDecision.LevelFor(Entries, [TestPrincipals.CarolToken, TestPrincipals.StaffToken]));
  }

  [Fact]
  public void LevelFor_DirectReadAndTagWrite_ReturnsWrite()
  {
    AccessEntry[] rows =
    [
      new(TestPrincipals.StaffToken, AccessLevel.Read, AclSource.Person),
      new(TestPrincipals.StaffToken, AccessLevel.Write, AclSource.TagGrant, Id(1), Id(2)),
    ];

    Assert.Equal(AccessLevel.Write, AccessDecision.LevelFor(rows, [TestPrincipals.StaffToken]));
  }

  [Fact]
  public void LevelFor_TwoTagRowsForOneToken_ReturnsTheHigher()
  {
    AccessEntry[] rows =
    [
      new(TestPrincipals.StaffToken, AccessLevel.Read, AclSource.TagGrant, Id(1), Id(2)),
      new(TestPrincipals.StaffToken, AccessLevel.Write, AclSource.TagGrant, Id(3), Id(4)),
    ];

    Assert.Equal(AccessLevel.Write, AccessDecision.LevelFor(rows, [TestPrincipals.StaffToken]));
  }

  [Fact]
  public void LevelFor_NoMatchingToken_ReturnsNull()
  {
    Assert.Null(AccessDecision.LevelFor(Entries, [TestPrincipals.CarolToken]));
  }

  [Fact]
  public void LevelFor_NoEntriesOrNoTokens_ReturnsNull()
  {
    Assert.Null(AccessDecision.LevelFor([], [TestPrincipals.AliceToken]));
    Assert.Null(AccessDecision.LevelFor(Entries, []));
  }

  [Fact]
  public void LevelFor_TokenInAnotherCase_DoesNotMatch()
  {
    Assert.Null(AccessDecision.LevelFor(Entries, [TestPrincipals.AliceToken.ToUpperInvariant()]));
  }

  [Theory]
  [InlineData(AccessLevel.Read, AccessLevel.Read, true)]
  [InlineData(AccessLevel.Read, AccessLevel.Write, false)]
  [InlineData(AccessLevel.Write, AccessLevel.Write, true)]
  [InlineData(AccessLevel.Delete, AccessLevel.Write, true)]
  [InlineData(AccessLevel.Write, AccessLevel.Manage, false)]
  [InlineData(AccessLevel.Manage, AccessLevel.Manage, true)]
  [InlineData(AccessLevel.Manage, AccessLevel.Read, true)]
  public void Allows_Level_IsAtLeastTheRequiredOne(AccessLevel held, AccessLevel required, bool expected)
  {
    Assert.Equal(expected, AccessDecision.Allows(held, required));
  }

  [Fact]
  public void Allows_NoLevel_IsFalse()
  {
    Assert.False(AccessDecision.Allows(null, AccessLevel.Read));
  }

  [Fact]
  public void LevelFor_NullArguments_Throw()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => AccessDecision.LevelFor(null!, []));
    Assert.Throws<ArgumentNullException>(() => AccessDecision.LevelFor([], null!));
  }

  private static Identity Id(int n) => Identity.FromGuid(new Guid(n, 0, 0, new byte[8]));
}