using Scrinium.Core.Security;
using static Scrinium.Core.Tests.AccessTagSamples;

namespace Scrinium.Core.Tests;

public sealed class AccessTagRowsTests
{
  [Fact]
  public void ForAdd_NoRows_AddsOneGrantRowPerGrant()
  {
    AccessRowChange change = AccessTagRows.ForAdd(CodingRule(), [AliceManage()]);

    Assert.Equal([AliceManage(), CodingGrantRow()], change.Entries);
    Assert.Equal([CodingGrantRow()], change.Added);
    Assert.Empty(change.Removed);
  }

  [Fact]
  public void ForAdd_HandOffRowOfTheGrant_ReplacesIt()
  {
    AccessRowChange change = AccessTagRows.ForAdd(CodingRule(), [AliceManage(), CodingHandOffRow()]);

    Assert.Equal([AliceManage(), CodingGrantRow()], change.Entries);
    Assert.Equal([CodingHandOffRow()], change.Removed);
  }

  [Fact]
  public void ForAdd_PersonRowForTheSameGroup_KeepsIt()
  {
    AccessEntry person = new(Coding, AccessLevel.Read, AclSource.Person);

    AccessRowChange change = AccessTagRows.ForAdd(CodingRule(), [AliceManage(), person]);

    Assert.Equal([AliceManage(), person, CodingGrantRow()], change.Entries);
  }

  [Fact]
  public void ForRemove_TakesBackOnlyTheTagsRows()
  {
    AccessEntry person = new(Coding, AccessLevel.Read, AclSource.Person);
    AccessEntry otherTag = new(Coding, AccessLevel.Read, AclSource.TagGrant, AuditGrantId, AuditTagId);

    AccessRowChange change = AccessTagRows.ForRemove(CodingRule(), [AliceManage(), person, CodingGrantRow(), otherTag]);

    Assert.Equal([AliceManage(), person, otherTag], change.Entries);
    Assert.Equal([CodingGrantRow()], change.Removed);
    Assert.Empty(change.Added);
  }

  [Fact]
  public void ForRemove_KeepReadAndNothingElseGivesRead_AddsAHandOffRow()
  {
    AccessRowChange change = AccessTagRows.ForRemove(CodingRule(keepRead: true), [AliceManage(), CodingGrantRow()]);

    Assert.Equal([AliceManage(), CodingHandOffRow()], change.Entries);
  }

  [Fact]
  public void ForRemove_KeepReadButAPersonRowGivesRead_AddsNoHandOffRow()
  {
    AccessEntry person = new(Coding, AccessLevel.Read, AclSource.Person);

    AccessRowChange change = AccessTagRows.ForRemove(CodingRule(keepRead: true), [AliceManage(), person, CodingGrantRow()]);

    Assert.Equal([AliceManage(), person], change.Entries);
  }

  [Fact]
  public void ForRemove_TagNotGranting_ChangesNothing()
  {
    AccessRowChange change = AccessTagRows.ForRemove(CodingRule(), [AliceManage()]);

    Assert.False(change.Changed);
    Assert.Equal([AliceManage()], change.Entries);
  }

  [Fact]
  public void Reconcile_LevelLowered_ReplacesTheRow()
  {
    AccessRowChange change = AccessTagRows.Reconcile(CodingRule(AccessLevel.Read), [AliceManage(), CodingGrantRow()]);

    Assert.Equal([AliceManage(), CodingGrantRow(AccessLevel.Read)], change.Entries);
    Assert.Equal([CodingGrantRow(AccessLevel.Read)], change.Added);
    Assert.Equal([CodingGrantRow()], change.Removed);
  }

  [Fact]
  public void Reconcile_GrantDeleted_RemovesItsRowWithoutHandOff()
  {
    AccessTagRule rule = CodingRule(keepRead: true) with { Grants = [] };

    AccessRowChange change = AccessTagRows.Reconcile(rule, [AliceManage(), CodingGrantRow()]);

    Assert.Equal([AliceManage()], change.Entries);
  }

  [Fact]
  public void Reconcile_RunTwice_ChangesNothingTheSecondTime()
  {
    AccessRowChange first = AccessTagRows.Reconcile(CodingRule(AccessLevel.Read), [AliceManage(), CodingGrantRow()]);

    AccessRowChange second = AccessTagRows.Reconcile(CodingRule(AccessLevel.Read), first.Entries);

    Assert.False(second.Changed);
  }

  [Fact]
  public void Reconcile_HandOffRow_Stays()
  {
    AccessRowChange change = AccessTagRows.Reconcile(CodingRule(), [AliceManage(), CodingHandOffRow(), CodingGrantRow()]);

    Assert.False(change.Changed);
  }
}