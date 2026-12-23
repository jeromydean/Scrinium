using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5 decision 11: the shared tag picker, with Create "…" for anyone with Write.
public sealed class TagPickerViewModelTests
{
  private static readonly TagSummary Finance = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "blue", null, false);
  private static readonly TagSummary Legal = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a2"), "Legal", "indigo", null, false);
  private static readonly TagSummary OldIntake = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a3"), "Intake", "blue", null, true);

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly List<TagSummary> _picked = [];
  private int _created;

  [Fact]
  public void FilterText_NoKnownTagHasTheName_OffersCreateAfterTheMatches()
  {
    TagPickerViewModel picker = Create(canCreate: true);

    picker.FilterText = "  Fin ";

    Assert.Equal([Finance], picker.Matches);
    Assert.True(picker.IsCreateOffered);
    Assert.Equal("Create \u201CFin\u201D", picker.CreateEntryText);
    Assert.False(picker.HasNothingToShow);
  }

  [Theory]
  [InlineData("finance")]
  [InlineData("INTAKE")]
  public void FilterText_AKnownTagHasTheName_DoesNotOfferCreate(string text)
  {
    TagPickerViewModel picker = Create(canCreate: true);

    picker.FilterText = text;

    Assert.False(picker.IsCreateOffered);
  }

  [Theory]
  [InlineData(false, "New")]
  [InlineData(true, "")]
  [InlineData(true, "   ")]
  public void FilterText_NotAllowedOrBlank_DoesNotOfferCreate(bool canCreate, string text)
  {
    TagPickerViewModel picker = Create(canCreate);

    picker.FilterText = text;

    Assert.False(picker.IsCreateOffered);
  }

  [Fact]
  public void FilterText_NothingMatchesAndCreateNotAllowed_HasNothingToShow()
  {
    TagPickerViewModel picker = Create(canCreate: false);

    picker.FilterText = "zzz";

    Assert.Empty(picker.Matches);
    Assert.True(picker.HasNothingToShow);
  }

  [Fact]
  public async Task Commit_WithMatches_PicksTheFirst()
  {
    TagPickerViewModel picker = Create(canCreate: true);
    picker.FilterText = "a";

    await picker.CommitCommand.ExecuteAsync(null);

    Assert.Equal([Finance], _picked);
  }

  [Fact]
  public async Task Commit_NoMatch_NeverCreates()
  {
    TagPickerViewModel picker = Create(canCreate: true);
    picker.FilterText = "Brand new";

    await picker.CommitCommand.ExecuteAsync(null);

    Assert.Empty(_picked);
    _api.Verify(a => a.CreateTagAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void DefaultColor_SomeColoursUsed_IsTheLeastUsedIgnoringArchivedFirstOnATie()
  {
    TagSummary archivedThird = new(Guid.NewGuid(), "Old", TagPalette.All[2].Name, null, true);

    TagSwatch color = TagPickerViewModel.DefaultColor([Finance, Legal, archivedThird]);

    Assert.Equal(TagPalette.All[2], color);
  }

  [Fact]
  public void DefaultColor_NoTags_IsTheFirstColour()
  {
    Assert.Equal(TagPalette.All[0], TagPickerViewModel.DefaultColor([]));
  }

  [Fact]
  public void BeginCreate_Offered_ChoosesTheLeastUsedColourAndShowsTheColourChoice()
  {
    TagPickerViewModel picker = Create(canCreate: true);
    picker.FilterText = "Coding";

    picker.BeginCreateCommand.Execute(null);

    Assert.True(picker.IsCreating);
    Assert.False(picker.IsCreateOffered);
    Assert.Equal(TagPalette.All[2], picker.NewTagColor);
  }

  [Fact]
  public async Task ConfirmCreate_New_CreatesWithTheChosenColourTellsTheHostAndPicksIt()
  {
    TagPickerViewModel picker = Create(canCreate: true);
    TagSummary coding = new(Guid.NewGuid(), "Coding", TagPalette.All[5].Name, null, false);
    _api.Setup(a => a.CreateTagAsync("Coding", TagPalette.All[5].Name, It.IsAny<CancellationToken>())).ReturnsAsync(new TagCreated(coding, AlreadyExisted: false));
    picker.FilterText = "Coding ";
    picker.BeginCreateCommand.Execute(null);
    picker.ChooseColorCommand.Execute(TagPalette.All[5]);

    await picker.ConfirmCreateCommand.ExecuteAsync(null);

    Assert.Equal([coding], _picked);
    Assert.Equal(1, _created);
    Assert.False(picker.IsCreating);
  }

  [Fact]
  public async Task ConfirmCreate_AnActiveTagHasTheName_PicksThatTagWithoutCreating()
  {
    TagPickerViewModel picker = Create(canCreate: true);
    TagSummary someoneElses = new(Guid.NewGuid(), "Coding", "blue", null, false);
    _api.Setup(a => a.CreateTagAsync("Coding", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new TagCreated(someoneElses, AlreadyExisted: true));
    picker.FilterText = "Coding";
    picker.BeginCreateCommand.Execute(null);

    await picker.ConfirmCreateCommand.ExecuteAsync(null);

    Assert.Equal([someoneElses], _picked);
    Assert.Equal(0, _created);
  }

  [Fact]
  public async Task ConfirmCreate_AnArchivedTagHasTheName_SaysSoAndPicksNothing()
  {
    TagPickerViewModel picker = Create(canCreate: true);
    TagSummary archived = new(Guid.NewGuid(), "Coding", "blue", null, true);
    _api.Setup(a => a.CreateTagAsync("Coding", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new TagCreated(archived, AlreadyExisted: true));
    picker.FilterText = "Coding";
    picker.BeginCreateCommand.Execute(null);

    await picker.ConfirmCreateCommand.ExecuteAsync(null);

    Assert.Empty(_picked);
    Assert.Equal(TagPickerViewModel.ArchivedNameMessage, picker.Message);
    Assert.True(picker.IsCreating);
  }

  [Fact]
  public async Task ConfirmCreate_ApiFails_ShowsTheMessage()
  {
    TagPickerViewModel picker = Create(canCreate: true);
    _api.Setup(a => a.CreateTagAsync("Coding", It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("Tag names are at most 64 characters."));
    picker.FilterText = "Coding";
    picker.BeginCreateCommand.Execute(null);

    await picker.ConfirmCreateCommand.ExecuteAsync(null);

    Assert.Empty(_picked);
    Assert.Equal("Tag names are at most 64 characters.", picker.Message);
  }

  [Fact]
  public void CancelCreate_WhileCreating_OffersCreateAgain()
  {
    TagPickerViewModel picker = Create(canCreate: true);
    picker.FilterText = "Coding";
    picker.BeginCreateCommand.Execute(null);

    picker.CancelCreateCommand.Execute(null);

    Assert.False(picker.IsCreating);
    Assert.True(picker.IsCreateOffered);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new TagPickerViewModel(null!, _ => Task.CompletedTask)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new TagPickerViewModel(_api.Object, null!)); // null! tests the guard.
  }

  private TagPickerViewModel Create(bool canCreate)
  {
    TagPickerViewModel picker = new(_api.Object, tag =>
    {
      _picked.Add(tag);
      return Task.CompletedTask;
    }, () =>
    {
      _created++;
      return Task.CompletedTask;
    });
    picker.Reset([Finance, Legal], [Finance, Legal, OldIntake], canCreate);
    return picker;
  }
}