using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: Access tags in the upload strip: the notice lists the tag's grants (there is no document yet).
public sealed class UploadChoiceAccessTagTests
{
  private static readonly TagSummary Coding = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1"), "Coding", "teal", null, false, TagKinds.Access);
  private static readonly AccessTagGrant EngineeringWrite = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000e1"), "Engineering", "write", true);

  private readonly Mock<IScriniumApiClient> _api = new();

  [Fact]
  public async Task PickAccessTag_Confirmed_JoinsTheStripWithItsShield()
  {
    UploadChoiceViewModel choice = await LoadedAsync();
    await choice.OpenTagPickerCommand.ExecuteAsync(null);
    Assert.Equal([Coding], choice.TagPicker.AccessMatches);

    Task picking = choice.TagPicker.PickCommand.ExecuteAsync(Coding);
    Assert.True(choice.Notice.IsOpen);
    Assert.Equal(["Engineering gets Write while this tag is on"], choice.Notice.Lines.Select(l => l.Text));
    choice.Notice.ConfirmCommand.Execute(null);
    await picking;

    PropertyTagItem tag = Assert.Single(choice.Tags);
    Assert.True(tag.IsAccess);
    Assert.Equal("Access tag: Engineering gets Write while this tag is on", tag.AccessTip);
    Assert.Equal([Coding.Id], choice.Choice.TagIds);
  }

  [Fact]
  public async Task PickAccessTag_Cancelled_LeavesTheStripAsItWas()
  {
    UploadChoiceViewModel choice = await LoadedAsync();
    await choice.OpenTagPickerCommand.ExecuteAsync(null);

    Task picking = choice.TagPicker.PickCommand.ExecuteAsync(Coding);
    choice.Notice.CancelCommand.Execute(null);
    await picking;

    Assert.Empty(choice.Tags);
    Assert.False(choice.HasChoice);
  }

  [Fact]
  public void UploadEffect_Grants_OneGetsLinePerGrant()
  {
    AccessTagSummary tag = new(Coding.Id, "Coding", "teal", null, [EngineeringWrite, new AccessTagGrant(Guid.NewGuid(), "Audit", "read", false)], true, false);

    IReadOnlyList<AccessTagEffectLine> lines = UploadChoiceViewModel.UploadEffect(tag);

    Assert.Equal(["Engineering gets Write while this tag is on", "Audit gets Read while this tag is on"], lines.Select(l => l.Text));
    Assert.All(lines, l => Assert.False(l.AboutCaller));
  }

  private async Task<UploadChoiceViewModel> LoadedAsync()
  {
    _api.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([Coding], "t1"));
    _api.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([], "d1"));
    _api.Setup(c => c.GetAccessTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new MetadataList<AccessTagSummary>([new AccessTagSummary(Coding.Id, "Coding", "teal", null, [EngineeringWrite], true, false)], "a1"));
    MetadataLists lists = new(_api.Object, TimeProvider.System);
    await lists.LoadAsync(TestContext.Current.CancellationToken);
    return new UploadChoiceViewModel(_api.Object, lists);
  }
}