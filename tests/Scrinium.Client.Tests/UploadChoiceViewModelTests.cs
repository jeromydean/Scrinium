using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5 slice 5: the Processing screen's "These uploads get" strip.
public sealed class UploadChoiceViewModelTests
{
  private static readonly DocumentTypeSummary Invoice = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b2"), "Invoice", null, false);
  private static readonly DocumentTypeSummary OldType = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b3"), "Old", null, true);
  private static readonly TagSummary Finance = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "blue", null, false);
  private static readonly TagSummary Urgent = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a2"), "Urgent", "red", null, false);

  private readonly Mock<IScriniumApiClient> _api = new();

  [Fact]
  public void New_NothingChosen_HasNoChoiceAndSendsNone()
  {
    UploadChoiceViewModel choice = Create();

    Assert.False(choice.HasChoice);
    Assert.Equal(string.Empty, choice.Summary);
    Assert.Null(choice.Choice.DocumentTypeId);
    Assert.Empty(choice.Choice.TagIds);
    Assert.True(choice.Given.IsEmpty);
    Assert.Equal("Choose a type", choice.TypeButtonText);
  }

  [Fact]
  public async Task ChooseTypeAndPickTags_Chosen_SummaryNamesThemAndChoiceCarriesTheIds()
  {
    UploadChoiceViewModel choice = await LoadedAsync();

    await choice.OpenTypePickerCommand.ExecuteAsync(null);
    choice.ChooseTypeCommand.Execute(choice.TypeChoices.Single(t => t.Id == Invoice.Id));
    await choice.OpenTagPickerCommand.ExecuteAsync(null);
    await choice.TagPicker.PickCommand.ExecuteAsync(Urgent);
    await choice.OpenTagPickerCommand.ExecuteAsync(null);
    await choice.TagPicker.PickCommand.ExecuteAsync(Finance);

    Assert.True(choice.HasChoice);
    Assert.Equal("Uploads get: Invoice \u00B7 Finance, Urgent", choice.Summary);
    Assert.Equal(Invoice.Id, choice.Choice.DocumentTypeId);
    Assert.Equal([Finance.Id, Urgent.Id], choice.Choice.TagIds);
    Assert.Equal("Invoice", choice.TypeButtonText);
    Assert.False(choice.IsTagPickerOpen);
  }

  [Fact]
  public async Task OpenTypePicker_ActiveTypes_OffersNoTypeAndTheActiveOnes()
  {
    UploadChoiceViewModel choice = await LoadedAsync();

    await choice.OpenTypePickerCommand.ExecuteAsync(null);

    Assert.True(choice.IsTypePickerOpen);
    Assert.Equal(["No type", "Invoice"], choice.TypeChoices.Select(t => t.Name));
  }

  [Fact]
  public async Task OpenTagPicker_ATagChosen_OffersOnlyTheOthersAndMayCreate()
  {
    UploadChoiceViewModel choice = await LoadedAsync();
    await choice.OpenTagPickerCommand.ExecuteAsync(null);
    await choice.TagPicker.PickCommand.ExecuteAsync(Finance);

    await choice.OpenTagPickerCommand.ExecuteAsync(null);

    Assert.Equal([Urgent], choice.TagPicker.Matches);
    Assert.True(choice.TagPicker.CanCreate);
  }

  [Fact]
  public void TypePicker_NoActiveTypes_IsDisabledWithTheReason()
  {
    UploadChoiceViewModel choice = Create();

    Assert.False(choice.IsTypePickerEnabled);
    Assert.Equal(DocumentPropertiesViewModel.NoTypesReason, choice.TypePickerTooltip);
  }

  [Fact]
  public async Task RemoveTagClearTypeAndClear_Chosen_TakeThemAway()
  {
    UploadChoiceViewModel choice = await LoadedAsync();
    await choice.OpenTypePickerCommand.ExecuteAsync(null);
    choice.ChooseTypeCommand.Execute(choice.TypeChoices.Single(t => t.Id == Invoice.Id));
    await choice.OpenTagPickerCommand.ExecuteAsync(null);
    await choice.TagPicker.PickCommand.ExecuteAsync(Finance);
    await choice.OpenTagPickerCommand.ExecuteAsync(null);
    await choice.TagPicker.PickCommand.ExecuteAsync(Urgent);

    choice.RemoveTagCommand.Execute(choice.Tags[0]);
    Assert.Equal(["Urgent"], choice.Tags.Select(t => t.Name));
    choice.ClearTypeCommand.Execute(null);
    Assert.Equal("Uploads get: Urgent", choice.Summary);
    choice.ClearCommand.Execute(null);

    Assert.False(choice.HasChoice);
    Assert.Empty(choice.Tags);
  }

  [Fact]
  public async Task ChooseType_NoType_ClearsTheType()
  {
    UploadChoiceViewModel choice = await LoadedAsync();
    await choice.OpenTypePickerCommand.ExecuteAsync(null);
    choice.ChooseTypeCommand.Execute(choice.TypeChoices.Single(t => t.Id == Invoice.Id));

    choice.ChooseTypeCommand.Execute(DocumentTypeChoice.None);

    Assert.False(choice.HasDocumentType);
    Assert.False(choice.HasChoice);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    MetadataLists lists = new(_api.Object, TimeProvider.System);
    Assert.Throws<ArgumentNullException>(() => new UploadChoiceViewModel(null!, lists)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new UploadChoiceViewModel(_api.Object, null!)); // null! tests the guard.
  }

  private UploadChoiceViewModel Create() => new(_api.Object, new MetadataLists(_api.Object, TimeProvider.System));

  private async Task<UploadChoiceViewModel> LoadedAsync()
  {
    _api.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([Urgent, Finance], "t1"));
    _api.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([Invoice, OldType], "d1"));
    MetadataLists lists = new(_api.Object, TimeProvider.System);
    await lists.LoadAsync(TestContext.Current.CancellationToken);
    return new UploadChoiceViewModel(_api.Object, lists);
  }
}