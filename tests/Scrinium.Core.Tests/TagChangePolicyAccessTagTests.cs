using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using static Scrinium.Core.Tests.AccessTagSamples;

namespace Scrinium.Core.Tests;

public sealed class TagChangePolicyAccessTagTests
{
  private static readonly Tag CodingTag = Tag.Create(CodingTagId, "Coding", TagColor.Teal, null, DateTimeOffset.UnixEpoch, TestPrincipals.Alice, TagKind.Access);
  private static readonly Tag Finance = Tag.Create(Identity.FromGuid(new Guid("7a900000-0000-4000-8000-000000000001")), "Finance", TagColor.Teal, null, DateTimeOffset.UnixEpoch, TestPrincipals.Alice);

  [Theory]
  [InlineData(TagChange.Add)]
  [InlineData(TagChange.Remove)]
  public void Allows_AccessTagWithManage_AllowsWithoutDelegation(TagChange change)
  {
    TagChangeDecision decision = TagChangePolicy.Allows(CodingTag, CodingRule(), change, AccessLevel.Manage, [TestPrincipals.AliceToken]);

    Assert.Equal(TagChangeDecision.Allow, decision);
  }

  [Theory]
  [InlineData(TagChange.Add, "Intake")]
  [InlineData(TagChange.Remove, "Coding")]
  public void Allows_ReadAndDelegateForTheChange_Allows(TagChange change, string group)
  {
    string token = group == "Intake" ? Intake : Coding;

    TagChangeDecision decision = TagChangePolicy.Allows(CodingTag, CodingRule(), change, AccessLevel.Read, [TestPrincipals.AliceToken, token]);

    Assert.Equal(TagChangeDecision.Allow, decision);
  }

  [Theory]
  [InlineData(TagChange.Add, "Only Intake may add this tag.")]
  [InlineData(TagChange.Remove, "Only Coding may remove this tag.")]
  public void Allows_WriteWithoutDelegate_RefusesNamingTheGroups(TagChange change, string reason)
  {
    TagChangeDecision decision = TagChangePolicy.Allows(CodingTag, CodingRule(), change, AccessLevel.Write, [TestPrincipals.AliceToken, AuditGroup]);

    Assert.Equal((false, reason), (decision.Allowed, decision.Reason));
  }

  [Fact]
  public void Allows_SeveralDelegates_JoinsTheirNames()
  {
    AccessTagRule rule = CodingRule() with { Adders = [new AccessTagGroup(Intake, "Intake"), new AccessTagGroup(AuditGroup, "Audit"), new AccessTagGroup(Coding, "Coding")] };

    TagChangeDecision decision = TagChangePolicy.Allows(CodingTag, rule, TagChange.Add, AccessLevel.Read, [TestPrincipals.AliceToken]);

    Assert.Equal("Only Intake, Audit or Coding may add this tag.", decision.Reason);
  }

  [Fact]
  public void Allows_DelegateWithoutRead_GivesTheReadOnlyReason()
  {
    TagChangeDecision decision = TagChangePolicy.Allows(CodingTag, CodingRule(), TagChange.Add, null, [Intake]);

    Assert.Equal((false, TagChangePolicy.ReadOnlyReason), (decision.Allowed, decision.Reason));
  }

  [Theory]
  [InlineData(TagChange.Add, "add")]
  [InlineData(TagChange.Remove, "remove")]
  public void Allows_EmptyDelegateSet_OnlyManage(TagChange change, string verb)
  {
    TagChangeDecision decision = TagChangePolicy.Allows(CodingTag, AuditRule(), change, AccessLevel.Write, [Coding]);

    Assert.Equal((false, "Only people with Manage on this document may " + verb + " this tag."), (decision.Allowed, decision.Reason));
  }

  [Fact]
  public void Allows_AccessTagWithoutRule_IsManageOnly()
  {
    TagChangeDecision decision = TagChangePolicy.Allows(CodingTag, null, TagChange.Add, AccessLevel.Write, [Intake]);

    Assert.False(decision.Allowed);
  }

  [Theory]
  [InlineData(AccessLevel.Write, true)]
  [InlineData(AccessLevel.Read, false)]
  public void Allows_TagIgnoresTheRuleAndNeedsWrite(AccessLevel level, bool allowed)
  {
    TagChangeDecision decision = TagChangePolicy.Allows(Finance, CodingRule(), TagChange.Add, level, [Intake]);

    Assert.Equal(allowed, decision.Allowed);
  }
}