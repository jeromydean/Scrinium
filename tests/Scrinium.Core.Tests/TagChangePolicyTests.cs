using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class TagChangePolicyTests
{
  private static readonly Tag Finance = Tag.Create(Identity.FromGuid(new Guid("7a900000-0000-4000-8000-000000000001")), "Finance", TagColor.Teal, null, DateTimeOffset.UnixEpoch, TestPrincipals.Alice);
  private static readonly string[] Tokens = ["user_a11ce000-0000-4000-8000-000000000001"];

  [Theory]
  [InlineData(AccessLevel.Write, TagChange.Add)]
  [InlineData(AccessLevel.Write, TagChange.Remove)]
  [InlineData(AccessLevel.Manage, TagChange.Add)]
  [InlineData(AccessLevel.Manage, TagChange.Remove)]
  public void Allows_WriteOrAbove_AllowsAddAndRemove(AccessLevel level, TagChange change)
  {
    TagChangeDecision decision = TagChangePolicy.Allows(Finance, null, change, level, Tokens);

    Assert.Equal(TagChangeDecision.Allow, decision);
  }

  [Theory]
  [InlineData(AccessLevel.Read, TagChange.Add)]
  [InlineData(AccessLevel.Read, TagChange.Remove)]
  [InlineData(null, TagChange.Add)]
  [InlineData(null, TagChange.Remove)]
  public void Allows_ReadOrNone_RefusesWithTheReadOnlyReason(AccessLevel? level, TagChange change)
  {
    TagChangeDecision decision = TagChangePolicy.Allows(Finance, null, change, level, Tokens);

    Assert.Equal((false, TagChangePolicy.ReadOnlyReason), (decision.Allowed, decision.Reason));
  }

  [Fact]
  public void ReadOnlyReason_Always_IsTheInspectorsWording()
  {
    Assert.Equal("You can view this document but not change it.", TagChangePolicy.ReadOnlyReason);
  }
}