using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Metadata;

// POC-5b slice 5: the words for Access tags, the Access tags in the shared lists, and the shield on result chips.
public sealed class AccessTagTextTests
{
  private static readonly AccessTagGrant EngineeringWrite = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000e1"), "Engineering", "write", true);
  private static readonly AccessTagGrant AuditRead = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000e2"), "Audit", "read", false);

  [Theory]
  [InlineData("write", "Write")]
  [InlineData("READ", "Read")]
  [InlineData("", "")]
  public void LevelName_Level_IsCapitalised(string level, string expected)
  {
    Assert.Equal(expected, AccessTagText.LevelName(level));
  }

  [Fact]
  public void GrantLine_Grant_SaysWhatItGives()
  {
    Assert.Equal("Engineering gets Write while this tag is on", AccessTagText.GrantLine(EngineeringWrite));
  }

  [Fact]
  public void Tip_SeveralGrants_JoinsThem()
  {
    Assert.Equal(
      "Access tag: Engineering gets Write while this tag is on; Audit gets Read while this tag is on",
      AccessTagText.Tip([EngineeringWrite, AuditRead]));
  }

  [Fact]
  public void Tip_NoGrantsKnown_IsJustAccessTag()
  {
    Assert.Equal("Access tag", AccessTagText.Tip(null));
    Assert.Equal("Access tag", AccessTagText.Tip([]));
  }

  [Fact]
  public async Task LoadAsync_AccessTags_KeepsThemWithRoutingAndTips()
  {
    Guid coding = Guid.NewGuid();
    Mock<IScriniumApiClient> api = new();
    api.Setup(a => a.GetAccessTagsAsync(null, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new MetadataList<AccessTagSummary>([new AccessTagSummary(coding, "Coding", "teal", null, [EngineeringWrite], false, true)], "a1"));
    MetadataLists lists = new(api.Object, TimeProvider.System);

    await lists.LoadAsync(TestContext.Current.CancellationToken);

    Assert.True(lists.HasRoutedTags);
    Assert.Equal("Coding", lists.FindAccessTag(coding)?.Name);
    Assert.Equal("Access tag: Engineering gets Write while this tag is on", lists.AccessTip(coding));
    Assert.Equal("Access tag", lists.AccessTip(Guid.NewGuid()));
  }

  [Fact]
  public async Task Clear_Loaded_ForgetsTheAccessTags()
  {
    Mock<IScriniumApiClient> api = new();
    api.Setup(a => a.GetAccessTagsAsync(null, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new MetadataList<AccessTagSummary>([new AccessTagSummary(Guid.NewGuid(), "Coding", "teal", null, [EngineeringWrite], false, true)], "a1"));
    MetadataLists lists = new(api.Object, TimeProvider.System);
    await lists.LoadAsync(TestContext.Current.CancellationToken);

    lists.Clear();

    Assert.Empty(lists.AccessTags);
    Assert.False(lists.HasRoutedTags);
  }

  [Fact]
  public void TagChips_AccessTag_GetsTheShieldAndTheTip()
  {
    Guid coding = Guid.NewGuid();

    IReadOnlyList<TagChipItem> chips = SearchResultItem.TagChips(
      [new HitTag(coding, "Coding", "teal", TagKinds.Access), new HitTag(Guid.NewGuid(), "Finance", "blue")],
      _ => "Access tag: Engineering gets Write while this tag is on");

    Assert.Equal(("Coding", true, "Access tag: Engineering gets Write while this tag is on"), (chips[0].Name, chips[0].IsAccess, chips[0].ToolTip));
    Assert.Equal("Filter by Access tag Coding", chips[0].FilterName);
    Assert.Equal(("Finance", false, "Filter by tag Finance"), (chips[1].Name, chips[1].IsAccess, chips[1].ToolTip));
  }
}