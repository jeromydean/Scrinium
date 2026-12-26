using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: Access tags in the inspector: the "what changes" notice, the DELETE answer (Undo, hand-off,
// losing Write), delegation for people with Read, and the shield's tooltip.
public sealed class DocumentPropertiesAccessTagTests
{
  private static readonly Guid BundleId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly DateTimeOffset At = new(2026, 12, 23, 14, 5, 0, TimeSpan.Zero);
  private static readonly TagSummary Coding = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1"), "Coding", "teal", null, false, TagKinds.Access);
  private static readonly TagSummary Finance = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "purple", null, false);
  private static readonly AccessTagEffectLine Gets = new("gets", "Engineering gets Write while this tag is on", false, "Engineering", "write", 1);
  private static readonly AccessTagEffectLine YouLose = new("caller_loses", "You will lose Write on this document", true, null, "write", 1);
  private static readonly AccessTagEffectLine Keeps = new("keeps", "Engineering keeps Read", false, "Engineering", "read", 1);

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly FakeTimeProvider _time = new(At);

  [Fact]
  public async Task AddTag_AccessTag_ShowsTheNoticeAndAddsOnlyAfterConfirm()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    AnswerEffect(Coding.Id, add: true, Gets);

    Task adding = properties.AddTagCommand.ExecuteAsync(Coding);

    Assert.True(properties.Notice.IsOpen);
    Assert.True(properties.HasUnfinishedEdit);
    Assert.Equal("Adding \u201CCoding\u201D changes access", properties.Notice.Heading);
    Assert.Equal("Add tag", properties.Notice.ConfirmText);
    Assert.Equal(["Engineering gets Write while this tag is on"], properties.Notice.Lines.Select(l => l.Text));
    _api.Verify(a => a.AddBundleTagAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

    properties.Notice.ConfirmCommand.Execute(null);
    await adding;

    _api.Verify(a => a.AddBundleTagAsync(BundleId, Coding.Id, It.IsAny<CancellationToken>()), Times.Once);
    PropertyTagItem added = Assert.Single(properties.Tags);
    Assert.True(added.IsAccess);
    Assert.True(properties.IsTagsSaved);
    Assert.True(properties.CanUndo);
  }

  [Fact]
  public async Task AddTag_AccessTagCancelled_ChangesNothing()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    AnswerEffect(Coding.Id, add: true, Gets);

    Task adding = properties.AddTagCommand.ExecuteAsync(Coding);
    properties.Notice.CancelCommand.Execute(null);
    await adding;

    Assert.False(properties.Notice.IsOpen);
    Assert.Empty(properties.Tags);
    _api.Verify(a => a.AddBundleTagAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task AddTag_Tag_AddsWithoutANotice()
  {
    DocumentPropertiesViewModel properties = Create(Details());

    await properties.AddTagCommand.ExecuteAsync(Finance);

    Assert.False(properties.Notice.IsOpen);
    _api.Verify(a => a.GetTagEffectAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    _api.Verify(a => a.AddBundleTagAsync(BundleId, Finance.Id, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RemoveTag_AccessTag_NoticeListsTheCallerFirst()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Coding)]));
    AnswerEffect(Coding.Id, add: false, Keeps, YouLose);

    Task removing = properties.RemoveTagCommand.ExecuteAsync(properties.Tags[0]);

    Assert.Equal("Remove tag", properties.Notice.ConfirmText);
    Assert.Collection(
      properties.Notice.Lines,
      l => Assert.Equal(new AccessTagNoticeLine("You will lose Write on this document", true), l),
      l => Assert.Equal(new AccessTagNoticeLine("Engineering keeps Read", false), l));
    properties.Notice.CancelCommand.Execute(null);
    await removing;
    _api.Verify(a => a.RemoveBundleTagAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.Single(properties.Tags);
  }

  [Fact]
  public async Task RemoveTag_CannotUndo_SavedNoticeHidesUndo()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Coding)]));
    AnswerEffect(Coding.Id, add: false, Keeps);
    AnswerRemoval(new TagRemoval(AccessLevels.Manage, CanUndo: false));

    await ConfirmRemoveAsync(properties);

    Assert.True(properties.IsTagsSaved);
    Assert.False(properties.CanUndo);
    await properties.UndoCommand.ExecuteAsync(null);
    _api.Verify(a => a.AddBundleTagAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task RemoveTag_CanUndo_SavedNoticeOffersUndo()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Coding)]));
    AnswerEffect(Coding.Id, add: false, Keeps);
    AnswerRemoval(new TagRemoval(AccessLevels.Manage, CanUndo: true));

    await ConfirmRemoveAsync(properties);

    Assert.True(properties.CanUndo);
  }

  [Fact]
  public async Task RemoveTag_CallerLosesSight_RaisesHandedOnAndLocks()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Coding)]));
    AnswerEffect(Coding.Id, add: false, YouLose);
    AnswerRemoval(new TagRemoval(null, CanUndo: false));
    int handedOn = 0;
    properties.HandedOn += (_, _) => handedOn++;

    await ConfirmRemoveAsync(properties);

    Assert.Equal(1, handedOn);
    Assert.True(properties.IsLocked);
    Assert.False(properties.IsTagsSaved);
    Assert.False(properties.CanUndo);
  }

  [Fact]
  public async Task RemoveTag_CallerDropsToRead_TurnsReadOnlyAndReloads()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Coding)]));
    AnswerEffect(Coding.Id, add: false, YouLose, Keeps);
    AnswerRemoval(new TagRemoval(AccessLevels.Read, CanUndo: false));
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(Details(canEdit: false));

    await ConfirmRemoveAsync(properties);

    Assert.False(properties.CanEdit);
    Assert.False(properties.CanChange);
    Assert.False(properties.IsLocked);
    Assert.Equal(DocumentPropertiesViewModel.ReadOnlyReason, properties.EditTitleTooltip);
    _api.Verify(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RemoveTag_AccessTagRemoved_RaisesAccessChanged()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Coding)]));
    AnswerEffect(Coding.Id, add: false, Keeps);
    AnswerRemoval(new TagRemoval(AccessLevels.Manage, CanUndo: true));
    int changed = 0;
    properties.AccessChanged += (_, _) => changed++;

    await ConfirmRemoveAsync(properties);

    Assert.Equal(1, changed);
  }

  [Fact]
  public async Task RemoveTag_ReadOnlyWithDelegation_ChipCanStillRemove()
  {
    DocumentPropertiesViewModel properties = Create(Details(canEdit: false, tags: [Tag(Coding)]));
    AnswerEffect(Coding.Id, add: false, Keeps);
    AnswerRemoval(new TagRemoval(AccessLevels.Read, CanUndo: false));

    Assert.True(properties.CanChangeTags);
    await ConfirmRemoveAsync(properties);

    _api.Verify(a => a.RemoveBundleTagAsync(BundleId, Coding.Id, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RefreshAddableTags_ReadOnlyOfferedADelegatedAccessTag_EnablesAdd()
  {
    DocumentPropertiesViewModel properties = Create(Details(canEdit: false));
    Assert.False(properties.CanAddTag);
    _api.Setup(a => a.GetAddableTagsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([Coding], null));

    await properties.RefreshAddableTagsAsync();

    Assert.True(properties.CanAddTag);
    Assert.Equal("Add a tag (T)", properties.AddTagTooltip);
    Assert.Empty(properties.TagPicker.Matches);
    Assert.Equal([Coding], properties.TagPicker.AccessMatches);
    Assert.False(properties.TagPicker.CanCreate);
  }

  [Fact]
  public async Task Load_AccessTag_ShieldTooltipShowsTheGrants()
  {
    _api.Setup(a => a.GetAccessTagsAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<AccessTagSummary>(
      [new AccessTagSummary(Coding.Id, "Coding", "teal", null, [new AccessTagGrant(Guid.NewGuid(), "Engineering", "write", true)], false, true)],
      "a"));
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Coding)]));

    await WaitForAsync(() => properties.Tags[0].AccessTip is not null && properties.Tags[0].AccessTip != "Access tag");

    Assert.Equal("Access tag: Engineering gets Write while this tag is on", properties.Tags[0].ToolTip);
  }

  private static async Task WaitForAsync(Func<bool> condition)
  {
    for (int i = 0; i < 100 && !condition(); i++)
    {
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    Assert.True(condition());
  }

  private static async Task ConfirmRemoveAsync(DocumentPropertiesViewModel properties)
  {
    Task removing = properties.RemoveTagCommand.ExecuteAsync(properties.Tags[0]);
    Assert.True(properties.Notice.IsOpen);
    properties.Notice.ConfirmCommand.Execute(null);
    await removing;
  }

  private DocumentPropertiesViewModel Create(BundleDetails details)
  {
    DocumentPropertiesViewModel properties = new(_api.Object, BundleId, _time, TimeZoneInfo.Utc);
    properties.Load(details);
    return properties;
  }

  private void AnswerEffect(Guid tagId, bool add, params AccessTagEffectLine[] lines) =>
    _api.Setup(a => a.GetTagEffectAsync(BundleId, tagId, add, It.IsAny<CancellationToken>())).ReturnsAsync(lines);

  private void AnswerRemoval(TagRemoval removal) =>
    _api.Setup(a => a.RemoveBundleTagAsync(BundleId, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(removal);

  private static BundleTag Tag(TagSummary tag, bool canRemove = true) => new(tag.Id, tag.Name, tag.Color, tag.Archived, canRemove, tag.Kind);

  private static BundleDetails Details(BundleTag[]? tags = null, bool canEdit = true) =>
    new(
      BundleId,
      10423,
      null,
      "Document 10423 · Lease.pdf",
      At,
      BundleDetails.CreatedByYou,
      2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 100, 2)],
      new PageTextCounts(2, 0, 0),
      new AccessSummary(1, 0, 0, 0),
      Tags: tags,
      PropertiesVersion: 1,
      CanEdit: canEdit);
}