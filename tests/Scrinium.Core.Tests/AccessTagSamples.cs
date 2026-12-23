using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

/// <summary>Synthetic groups and Access tag rules for the POC-5b tests: Intake adds "Coding", Coding removes it.</summary>
public static class AccessTagSamples
{
  /// <summary>The tag's id.</summary>
  public static readonly Identity CodingTagId = Identity.FromGuid(new Guid("7a900000-0000-4000-8000-0000000000c0"));

  /// <summary>A second Access tag's id.</summary>
  public static readonly Identity AuditTagId = Identity.FromGuid(new Guid("7a900000-0000-4000-8000-0000000000a0"));

  /// <summary>The Coding grant's id.</summary>
  public static readonly Identity CodingGrantId = Identity.FromGuid(new Guid("9a000000-0000-4000-8000-0000000000c1"));

  /// <summary>The Audit grant's id.</summary>
  public static readonly Identity AuditGrantId = Identity.FromGuid(new Guid("9a000000-0000-4000-8000-0000000000a1"));

  /// <summary>Intake's token.</summary>
  public static readonly string Intake = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("91000000-0000-4000-8000-000000000001")));

  /// <summary>Coding's token.</summary>
  public static readonly string Coding = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("92000000-0000-4000-8000-000000000002")));

  /// <summary>Audit's token.</summary>
  public static readonly string AuditGroup = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("93000000-0000-4000-8000-000000000003")));

  /// <summary>The "Coding" tag: Coding gets <paramref name="level"/>; Intake adds it, Coding removes it.</summary>
  public static AccessTagRule CodingRule(AccessLevel level = AccessLevel.Write, bool keepRead = false) =>
    new(
      CodingTagId,
      [new AccessTagRuleGrant(CodingGrantId, Coding, "Coding", level, keepRead)],
      [new AccessTagGroup(Intake, "Intake")],
      [new AccessTagGroup(Coding, "Coding")]);

  /// <summary>Another tag also granting Coding (Read), with no delegation.</summary>
  public static AccessTagRule AuditRule() =>
    new(AuditTagId, [new AccessTagRuleGrant(AuditGrantId, Coding, "Coding", AccessLevel.Read, false)], [], []);

  /// <summary>The Coding tag's grant row.</summary>
  public static AccessEntry CodingGrantRow(AccessLevel level = AccessLevel.Write) => new(Coding, level, AclSource.TagGrant, CodingGrantId, CodingTagId);

  /// <summary>The Coding tag's hand-off row.</summary>
  public static AccessEntry CodingHandOffRow() => new(Coding, AccessLevel.Read, AclSource.TagHandOff, CodingGrantId, CodingTagId);

  /// <summary>Alice's Manage as the uploader.</summary>
  public static AccessEntry AliceManage() => new(TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.UploadDefault);
}