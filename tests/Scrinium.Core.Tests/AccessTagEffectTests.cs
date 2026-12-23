using Scrinium.Core.Metadata;
using Scrinium.Core.Security;
using static Scrinium.Core.Tests.AccessTagSamples;

namespace Scrinium.Core.Tests;

public sealed class AccessTagEffectTests
{
  [Fact]
  public void Describe_AddToAGroupWithout_Gets()
  {
    IReadOnlyList<AccessTagEffectLine> lines = AccessTagEffect.Describe(CodingRule(), TagChange.Add, [AliceManage()], [TestPrincipals.AliceToken]);

    AccessTagEffectLine line = Assert.Single(lines);
    Assert.Equal("Coding gets Write while this tag is on", line.Text);
  }

  [Fact]
  public void Describe_AddToAGroupThatAlreadyHasIt_AlreadyHas()
  {
    AccessEntry person = new(Coding, AccessLevel.Write, AclSource.Person);

    IReadOnlyList<AccessTagEffectLine> lines = AccessTagEffect.Describe(CodingRule(), TagChange.Add, [AliceManage(), person], [TestPrincipals.AliceToken]);

    Assert.Equal("Coding already has Write", Assert.Single(lines).Text);
  }

  [Fact]
  public void Describe_RemoveWithKeepRead_LosesAndKeeps()
  {
    IReadOnlyList<AccessTagEffectLine> lines = AccessTagEffect.Describe(CodingRule(keepRead: true), TagChange.Remove, [AliceManage(), CodingGrantRow()], [TestPrincipals.AliceToken]);

    Assert.Equal(["Coding loses Write", "Coding keeps Read"], lines.Select(l => l.Text));
  }

  [Fact]
  public void Describe_CallerInTheGroupLosesWrite_SaysSoFirst()
  {
    IReadOnlyList<AccessTagEffectLine> lines = AccessTagEffect.Describe(CodingRule(keepRead: true), TagChange.Remove, [AliceManage(), CodingGrantRow()], [Coding]);

    Assert.Equal(["You will lose Write on this document", "Coding loses Write", "Coding keeps Read"], lines.Select(l => l.Text));
    Assert.True(lines[0].AboutCaller);
  }

  [Fact]
  public void Describe_CallerLosesEverything_NoLongerSees()
  {
    IReadOnlyList<AccessTagEffectLine> lines = AccessTagEffect.Describe(CodingRule(), TagChange.Remove, [AliceManage(), CodingGrantRow()], [Coding]);

    Assert.Equal(["You will no longer see this document", "Coding loses Write"], lines.Select(l => l.Text));
  }

  [Fact]
  public void Describe_RemoveWhenAnotherTagGrantsTheSame_Keeps()
  {
    AccessEntry otherTag = new(Coding, AccessLevel.Write, AclSource.TagGrant, AuditGrantId, AuditTagId);

    IReadOnlyList<AccessTagEffectLine> lines = AccessTagEffect.Describe(CodingRule(), TagChange.Remove, [AliceManage(), CodingGrantRow(), otherTag], [TestPrincipals.AliceToken]);

    Assert.Equal("Coding keeps Write", Assert.Single(lines).Text);
  }

  [Fact]
  public void Describe_SeveralChanges_AppliesThemInOrder()
  {
    AccessTagChangeRequest[] changes = [new(CodingRule(), TagChange.Remove), new(AuditRule(), TagChange.Add)];

    IReadOnlyList<AccessTagEffectLine> lines = AccessTagEffect.Describe(changes, [AliceManage(), CodingGrantRow()], [Coding]);

    Assert.Equal(["You will lose Write on this document", "Coding loses Write", "Coding gets Read while this tag is on"], lines.Select(l => l.Text));
  }

  [Fact]
  public void Sum_SeveralDocuments_CountsEachLineCallerFirst()
  {
    AccessTagEffectLine gets = new(AccessTagEffectKind.Gets, "Coding", AccessLevel.Write);
    AccessTagEffectLine loses = new(AccessTagEffectKind.CallerLoses, null, AccessLevel.Write);

    IReadOnlyList<AccessTagEffectCount> counts = AccessTagEffect.Sum([[gets], [gets, loses], [gets]]);

    Assert.Equal(["You will lose Write on 1 document", "Coding gets Write on 3 documents"], counts.Select(c => c.Text));
  }

  [Fact]
  public void Sum_NoDocuments_IsEmpty()
  {
    Assert.Empty(AccessTagEffect.Sum([]));
  }

  [Theory]
  [InlineData(AccessTagEffectKind.CallerLosesSight, null, "You will no longer see 2 documents")]
  [InlineData(AccessTagEffectKind.AlreadyHas, AccessLevel.Read, "Coding already has Read on 2 documents")]
  [InlineData(AccessTagEffectKind.Loses, AccessLevel.Write, "Coding loses Write on 2 documents")]
  [InlineData(AccessTagEffectKind.Keeps, AccessLevel.Read, "Coding keeps Read on 2 documents")]
  public void TextFor_EachKind_SaysTheCount(AccessTagEffectKind kind, AccessLevel? level, string text)
  {
    AccessTagEffectLine line = new(kind, kind == AccessTagEffectKind.CallerLosesSight ? null : "Coding", level);

    Assert.Equal(text, line.TextFor(2));
  }
}