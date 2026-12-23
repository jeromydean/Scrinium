using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: Access tags in the tag picker: their own list after the Tags; Create never makes one.
public sealed class TagPickerAccessTagTests
{
  private static readonly TagSummary Finance = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "blue", null, false);
  private static readonly TagSummary Coding = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1"), "Coding", "teal", null, false, TagKinds.Access);

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly List<TagSummary> _picked = [];

  [Fact]
  public void Reset_BothKinds_ListsAccessTagsSeparately()
  {
    TagPickerViewModel picker = Create();

    picker.Reset([Coding, Finance], [], canCreate: true);

    Assert.Equal([Finance], picker.Matches);
    Assert.Equal([Coding], picker.AccessMatches);
    Assert.True(picker.HasAccessMatches);
  }

  [Fact]
  public async Task Commit_OnlyAnAccessTagMatches_PicksIt()
  {
    TagPickerViewModel picker = Create();
    picker.Reset([Coding, Finance], [], canCreate: true);
    picker.FilterText = "cod";

    await picker.CommitCommand.ExecuteAsync(null);

    Assert.Equal([Coding], _picked);
    Assert.False(picker.HasNothingToShow);
  }

  [Fact]
  public void FilterText_AccessTagsName_OffersNoCreate()
  {
    TagPickerViewModel picker = Create();
    picker.Reset([Coding], [], canCreate: true);

    picker.FilterText = "Coding";

    Assert.False(picker.IsCreateOffered);
  }

  [Fact]
  public async Task ConfirmCreate_NewName_CreatesATagNeverAnAccessTag()
  {
    TagSummary created = new(Guid.NewGuid(), "Intake", "teal", null, false);
    _api.Setup(a => a.CreateTagAsync("Intake", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new TagCreated(created, false));
    TagPickerViewModel picker = Create();
    picker.Reset([Coding], [], canCreate: true);
    picker.FilterText = "Intake";
    picker.BeginCreateCommand.Execute(null);

    await picker.ConfirmCreateCommand.ExecuteAsync(null);

    TagSummary picked = Assert.Single(_picked);
    Assert.False(picked.IsAccess);
  }

  private TagPickerViewModel Create() => new(_api.Object, tag =>
  {
    _picked.Add(tag);
    return Task.CompletedTask;
  });
}