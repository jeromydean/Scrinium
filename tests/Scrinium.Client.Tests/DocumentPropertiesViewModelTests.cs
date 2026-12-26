using System.Net;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5 slice 4: the inspector's title, type and tags, saved one field at a time with the version check.
public sealed class DocumentPropertiesViewModelTests
{
  private static readonly Guid BundleId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly DateTimeOffset At = new(2026, 12, 23, 14, 5, 0, TimeSpan.Zero);
  private static readonly BundleDocumentType Contract = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b1"), "Contract", false);
  private static readonly BundleDocumentType Invoice = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b2"), "Invoice", false);
  private static readonly TagSummary Finance = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "teal", null, false);
  private static readonly TagSummary Legal = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a2"), "Legal", "purple", null, false);

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly FakeTimeProvider _time = new(At);

  [Fact]
  public void Load_Details_ShowsTitleTypeTagsAndLastChanged()
  {
    DocumentPropertiesViewModel properties = Create(Details(title: "Lease", type: Contract, tags: [Tag(Legal, canRemove: false), Tag(Finance)], changedBy: "Alex Morgan"));

    Assert.True(properties.IsLoaded);
    Assert.Equal("Lease", properties.StoredTitle);
    Assert.Equal("Lease", properties.DisplayTitle);
    Assert.Equal("Document 10423 · Lease.pdf", properties.TitlePlaceholder);
    Assert.Equal("Contract", properties.DocumentTypeText);
    Assert.Equal(["Finance", "Legal"], properties.Tags.Select(t => t.Name));
    Assert.False(properties.Tags[1].CanRemove);
    Assert.Equal("Last changed by Alex Morgan, 23 Dec 2026 14:05", properties.LastChangedText);
    Assert.True(properties.CanChange);
    Assert.Equal("Edit the title (F2)", properties.EditTitleTooltip);
  }

  [Fact]
  public void Load_ArchivedTypeNoTitleNobodyChanged_ShowsArchivedAndFallback()
  {
    DocumentPropertiesViewModel properties = Create(Details(type: Contract with { Archived = true }));

    Assert.Equal("Contract (archived)", properties.DocumentTypeText);
    Assert.Equal("Document 10423 · Lease.pdf", properties.DisplayTitle);
    Assert.Null(properties.LastChangedText);
  }

  [Fact]
  public void Load_WithoutWrite_EverythingDisabledWithTheReadOnlyReason()
  {
    DocumentPropertiesViewModel properties = Create(Details(canEdit: false, tags: [Tag(Finance)]));

    Assert.False(properties.CanChange);
    Assert.Equal(DocumentPropertiesViewModel.ReadOnlyReason, properties.EditTitleTooltip);
    Assert.False(properties.IsTypePickerEnabled);
    Assert.Equal(DocumentPropertiesViewModel.ReadOnlyReason, properties.TypePickerTooltip);
    Assert.False(properties.CanAddTag);
    Assert.Equal(DocumentPropertiesViewModel.ReadOnlyReason, properties.AddTagTooltip);
  }

  [Fact]
  public async Task StartEditTitle_ReloadsThenOpensTheBoxWithTheStoredTitle()
  {
    DocumentPropertiesViewModel properties = Create(Details(title: "Lease"));
    AnswerDetails(Details(title: "Lease v2", version: 2));

    await properties.StartEditTitleCommand.ExecuteAsync(null);

    Assert.True(properties.IsEditingTitle);
    Assert.Equal("Lease v2", properties.TitleText);
    _api.Verify(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task StartEditTitle_NoTitle_BoxStartsEmpty()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    AnswerDetails(Details());

    await properties.StartEditTitleCommand.ExecuteAsync(null);

    Assert.Equal(string.Empty, properties.TitleText);
  }

  [Fact]
  public async Task StartEditTitle_WithoutWrite_DoesNothing()
  {
    DocumentPropertiesViewModel properties = Create(Details(canEdit: false));

    await properties.StartEditTitleCommand.ExecuteAsync(null);

    Assert.False(properties.IsEditingTitle);
    _api.Verify(a => a.GetBundleDetailsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task CommitTitle_NewText_SavesWithTheVersionShowsSavedAndClosesTheBox()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "  Office lease ";
    AnswerSave(3, Props(4, "Office lease"));
    int titleChanges = 0;
    properties.TitleChanged += (_, _) => titleChanges++;

    await properties.CommitTitleCommand.ExecuteAsync(null);

    _api.Verify(a => a.UpdateBundlePropertiesAsync(BundleId, 3, BundlePropertiesChange.ForTitle("Office lease"), It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(properties.IsEditingTitle);
    Assert.Equal("Office lease", properties.StoredTitle);
    Assert.True(properties.IsTitleSaved);
    Assert.Equal(1, titleChanges);
  }

  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  public async Task CommitTitle_EmptyBox_ClearsTheTitle(string text)
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = text;
    AnswerSave(3, Props(4, null));

    await properties.CommitTitleCommand.ExecuteAsync(null);

    _api.Verify(a => a.UpdateBundlePropertiesAsync(BundleId, 3, BundlePropertiesChange.ForTitle(null), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Null(properties.StoredTitle);
    Assert.Equal("Document 10423 · Lease.pdf", properties.DisplayTitle);
  }

  [Fact]
  public async Task CommitTitle_Unchanged_ClosesTheBoxWithoutSaving()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease"));
    properties.TitleText = " Lease ";

    await properties.CommitTitleCommand.ExecuteAsync(null);

    Assert.False(properties.IsEditingTitle);
    VerifyNoSave();
  }

  [Fact]
  public async Task CancelTitle_Esc_ClosesTheBoxWithoutSaving()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease"));
    properties.TitleText = "Something else";

    properties.CancelTitleCommand.Execute(null);
    await properties.CommitTitleCommand.ExecuteAsync(null);

    Assert.False(properties.IsEditingTitle);
    Assert.Equal("Lease", properties.StoredTitle);
    VerifyNoSave();
  }

  [Fact]
  public async Task UndoAfterTitleSave_SavesThePreviousTitleWithTheNewVersion()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Office lease";
    AnswerSave(3, Props(4, "Office lease"));
    await properties.CommitTitleCommand.ExecuteAsync(null);
    AnswerSave(4, Props(5, "Lease"));

    await properties.UndoCommand.ExecuteAsync(null);

    _api.Verify(a => a.UpdateBundlePropertiesAsync(BundleId, 4, BundlePropertiesChange.ForTitle("Lease"), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Lease", properties.StoredTitle);
  }

  [Fact]
  public async Task SavedNotice_AfterFiveSeconds_Disappears()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Office lease";
    AnswerSave(3, Props(4, "Office lease"));
    await properties.CommitTitleCommand.ExecuteAsync(null);

    _time.Advance(DocumentPropertiesViewModel.SavedNoticeDuration);
    await properties.SavedNoticeExpiry;

    Assert.Equal(PropertyField.None, properties.SavedField);
  }

  [Fact]
  public async Task OpenTypePicker_LoadsActiveTypesWithNoTypeFirstAndFiltersAsYouType()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    AnswerDetails(Details());
    AnswerTypes(new DocumentTypeSummary(Invoice.Id, "Invoice", null, false), new DocumentTypeSummary(Contract.Id, "Contract", null, false), new DocumentTypeSummary(Guid.NewGuid(), "Old", null, true));

    await properties.OpenTypePickerCommand.ExecuteAsync(null);

    Assert.True(properties.IsTypePickerOpen);
    Assert.Equal(["No type", "Contract", "Invoice"], properties.TypeChoices.Select(c => c.Label));

    properties.TypeFilterText = "inv";

    Assert.Equal(["Invoice"], properties.TypeChoices.Select(c => c.Label));
  }

  [Fact]
  public async Task OpenTypePicker_NoTypes_StaysClosedAndSaysWhoAddsThem()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    AnswerDetails(Details());
    AnswerTypes();

    await properties.OpenTypePickerCommand.ExecuteAsync(null);

    Assert.False(properties.IsTypePickerOpen);
    Assert.False(properties.IsTypePickerEnabled);
    Assert.Equal(DocumentPropertiesViewModel.NoTypesReason, properties.TypePickerTooltip);
  }

  [Fact]
  public async Task SetDocumentType_PickedThenCleared_SavesEachWithItsVersion()
  {
    DocumentPropertiesViewModel properties = Create(Details(version: 2));
    AnswerSave(2, Props(3, null, Contract));
    AnswerSave(3, Props(4, null));

    await properties.SetDocumentTypeCommand.ExecuteAsync(new DocumentTypeChoice(Contract.Id, "Contract"));
    Assert.Equal("Contract", properties.DocumentTypeText);
    Assert.True(properties.IsTypeSaved);

    await properties.SetDocumentTypeCommand.ExecuteAsync(DocumentTypeChoice.None);

    _api.Verify(a => a.UpdateBundlePropertiesAsync(BundleId, 2, BundlePropertiesChange.ForDocumentType(Contract.Id), It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(a => a.UpdateBundlePropertiesAsync(BundleId, 3, BundlePropertiesChange.ForDocumentType(null), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("No type", properties.DocumentTypeText);
  }

  [Fact]
  public async Task SetDocumentType_SameAsCurrent_SavesNothing()
  {
    DocumentPropertiesViewModel properties = Create(Details(type: Contract));

    await properties.SetDocumentTypeCommand.ExecuteAsync(new DocumentTypeChoice(Contract.Id, "Contract"));

    VerifyNoSave();
  }

  [Fact]
  public async Task UndoAfterTypeSave_RestoresTheOldType()
  {
    DocumentPropertiesViewModel properties = Create(Details(version: 2, type: Invoice));
    AnswerSave(2, Props(3, null, Contract));
    await properties.SetDocumentTypeCommand.ExecuteAsync(new DocumentTypeChoice(Contract.Id, "Contract"));
    AnswerSave(3, Props(4, null, Invoice));

    await properties.UndoCommand.ExecuteAsync(null);

    _api.Verify(a => a.UpdateBundlePropertiesAsync(BundleId, 3, BundlePropertiesChange.ForDocumentType(Invoice.Id), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Invoice", properties.DocumentTypeText);
  }

  [Fact]
  public async Task AddTag_Picked_AddsItInNameOrderShowsSavedAndUndoRemovesIt()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Legal)]));
    AnswerAddable([Finance], null);
    await properties.OpenTagPickerCommand.ExecuteAsync(null);
    Assert.True(properties.IsTagPickerOpen);

    await properties.AddTagCommand.ExecuteAsync(Finance);

    _api.Verify(a => a.AddBundleTagAsync(BundleId, Finance.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(["Finance", "Legal"], properties.Tags.Select(t => t.Name));
    Assert.True(properties.Tags[0].CanRemove);
    Assert.Empty(properties.TagPicker.Matches);
    Assert.True(properties.IsTagsSaved);

    await properties.UndoCommand.ExecuteAsync(null);

    _api.Verify(a => a.RemoveBundleTagAsync(BundleId, Finance.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(["Legal"], properties.Tags.Select(t => t.Name));
  }

  [Fact]
  public async Task RemoveTag_Removable_RemovesItAndUndoAddsItBack()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Finance)]));

    await properties.RemoveTagCommand.ExecuteAsync(properties.Tags[0]);
    Assert.Empty(properties.Tags);

    await properties.UndoCommand.ExecuteAsync(null);

    _api.Verify(a => a.RemoveBundleTagAsync(BundleId, Finance.Id, It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(a => a.AddBundleTagAsync(BundleId, Finance.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(["Finance"], properties.Tags.Select(t => t.Name));
  }

  [Fact]
  public async Task RemoveTag_NotRemovable_DoesNothing()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Finance, canRemove: false)]));

    await properties.RemoveTagCommand.ExecuteAsync(properties.Tags[0]);

    _api.Verify(a => a.RemoveBundleTagAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.Single(properties.Tags);
  }

  [Theory]
  [InlineData(AddableTags.NoTags, DocumentPropertiesViewModel.NoTagsReason)]
  [InlineData(AddableTags.NotAllowed, DocumentPropertiesViewModel.ReadOnlyReason)]
  [InlineData(AddableTags.AllApplied, DocumentPropertiesViewModel.AllAppliedReason)]
  public async Task RefreshAddableTags_NoneToAdd_DisablesAddWithTheReason(string reason, string tooltip)
  {
    DocumentPropertiesViewModel properties = Create(Details());
    AnswerAddable([], reason);

    await properties.RefreshAddableTagsAsync();

    Assert.False(properties.CanAddTag);
    Assert.Equal(tooltip, properties.AddTagTooltip);
  }

  [Fact]
  public async Task AddTagFilter_AsYouType_NarrowsTheList()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    AnswerAddable([Finance, Legal], null);
    await properties.RefreshAddableTagsAsync();

    properties.TagPicker.FilterText = "leg";

    Assert.Equal([Legal], properties.TagPicker.Matches);
  }

  [Fact]
  public async Task RefreshAddableTags_NoTagsButMayCreate_EnablesAddAndOffersCreate()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    _api.Setup(a => a.GetAddableTagsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([], AddableTags.NoTags, CanCreate: true));

    await properties.OpenTagPickerCommand.ExecuteAsync(null);
    properties.TagPicker.FilterText = "Intake";

    Assert.True(properties.CanAddTag);
    Assert.True(properties.IsTagPickerOpen);
    Assert.True(properties.TagPicker.IsCreateOffered);
  }

  [Fact]
  public async Task RefreshAddableTags_AllAppliedButMayCreate_EnablesAddWithOnlyTheCreateEntry()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Finance)]));
    _api.Setup(a => a.GetAddableTagsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([], AddableTags.AllApplied, CanCreate: true));

    await properties.OpenTagPickerCommand.ExecuteAsync(null);
    properties.TagPicker.FilterText = "Intake";

    Assert.True(properties.CanAddTag);
    Assert.Equal("Add a tag (T)", properties.AddTagTooltip);
    Assert.True(properties.IsTagPickerOpen);
    Assert.Empty(properties.TagPicker.Matches);
    Assert.True(properties.TagPicker.IsCreateOffered);
  }

  [Fact]
  public async Task TagPicker_TagCreated_AddsItToTheDocumentAndRaisesTagCreated()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    TagSummary intake = new(Guid.NewGuid(), "Intake", "teal", null, false);
    _api.Setup(a => a.GetAddableTagsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([], AddableTags.NoTags, CanCreate: true));
    _api.Setup(a => a.CreateTagAsync("Intake", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new TagCreated(intake, AlreadyExisted: false));
    int created = 0;
    properties.TagCreated += (_, _) => created++;
    await properties.OpenTagPickerCommand.ExecuteAsync(null);
    properties.TagPicker.FilterText = "Intake";

    properties.TagPicker.BeginCreateCommand.Execute(null);
    await properties.TagPicker.ConfirmCreateCommand.ExecuteAsync(null);

    _api.Verify(a => a.AddBundleTagAsync(BundleId, intake.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(["Intake"], properties.Tags.Select(t => t.Name));
    Assert.Equal(1, created);
  }

  [Fact]
  public void ShowTagInSearch_ChipClicked_RaisesTagFilterRequested()
  {
    DocumentPropertiesViewModel properties = Create(Details(tags: [Tag(Finance)]));
    TagChipItem? requested = null;
    properties.TagFilterRequested += (_, tag) => requested = tag;

    properties.ShowTagInSearchCommand.Execute(properties.Tags[0]);

    Assert.Equal((Finance.Id, "Finance", "teal"), (requested?.Id, requested?.Name, requested?.Swatch.Name));
  }

  [Fact]
  public async Task CommitTitle_SameFieldChangedByOthers_KeepsTheBoxAndShowsWhoChangedItToWhat()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Mine";
    AnswerConflict(3, Props(4, "Theirs", changedBy: "Jordan Lee"));

    await properties.CommitTitleCommand.ExecuteAsync(null);

    Assert.True(properties.IsEditingTitle);
    Assert.Equal("Mine", properties.TitleText);
    Assert.Equal("Jordan Lee changed the title to “Theirs” at 14:05.", properties.ConflictText);
    Assert.Equal(PropertyField.None, properties.SavedField);
  }

  [Fact]
  public async Task UseMine_AfterConflict_SavesTheUsersTextAgainstTheNewVersion()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Mine";
    AnswerConflict(3, Props(4, "Theirs", changedBy: "Jordan Lee"));
    await properties.CommitTitleCommand.ExecuteAsync(null);
    AnswerSave(4, Props(5, "Mine"));

    await properties.UseMineCommand.ExecuteAsync(null);

    _api.Verify(a => a.UpdateBundlePropertiesAsync(BundleId, 4, BundlePropertiesChange.ForTitle("Mine"), It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(properties.HasConflict);
    Assert.Equal("Mine", properties.StoredTitle);
    Assert.False(properties.IsEditingTitle);
  }

  [Fact]
  public async Task KeepTheirs_AfterConflict_DropsTheUsersTextAndShowsTheirs()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Mine";
    AnswerConflict(3, Props(4, "Theirs", changedBy: "Jordan Lee"));
    await properties.CommitTitleCommand.ExecuteAsync(null);

    properties.KeepTheirsCommand.Execute(null);

    Assert.False(properties.HasConflict);
    Assert.False(properties.IsEditingTitle);
    Assert.Equal("Theirs", properties.StoredTitle);
    Assert.Equal(1, _api.Invocations.Count(i => i.Method.Name == nameof(IScriniumApiClient.UpdateBundlePropertiesAsync)));
  }

  [Fact]
  public async Task CommitTitle_OtherFieldChangedByOthers_SavesAgainSilentlyAndNotesIt()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Mine";
    AnswerConflict(3, Props(4, "Lease", Invoice, changedBy: "Jordan Lee"));
    AnswerSave(4, Props(5, "Mine", Invoice));

    await properties.CommitTitleCommand.ExecuteAsync(null);

    Assert.False(properties.HasConflict);
    Assert.Equal("Mine", properties.StoredTitle);
    Assert.Equal("Invoice", properties.DocumentTypeText);
    Assert.Equal("Jordan Lee also changed the type at 14:05.", properties.NoteText);
    Assert.True(properties.IsTitleSaved);
  }

  [Fact]
  public async Task CommitTitle_SecondConflictInARow_ShowsTheNotice()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Mine";
    AnswerConflict(3, Props(4, "Lease", Invoice, changedBy: "Jordan Lee"));
    AnswerConflict(4, Props(5, "Theirs", Invoice, changedBy: "Sam Diaz"));

    await properties.CommitTitleCommand.ExecuteAsync(null);

    Assert.Equal("Sam Diaz changed the title to “Theirs” at 14:05.", properties.ConflictText);
    Assert.True(properties.IsEditingTitle);
  }

  [Fact]
  public async Task SetDocumentType_TypeChangedByOthers_ShowsTheTypeConflict()
  {
    DocumentPropertiesViewModel properties = Create(Details(version: 2));
    AnswerConflict(2, Props(3, null, Invoice, changedBy: "Jordan Lee"));

    await properties.SetDocumentTypeCommand.ExecuteAsync(new DocumentTypeChoice(Contract.Id, "Contract"));

    Assert.Equal("Jordan Lee set the type to Invoice at 14:05.", properties.ConflictText);
  }

  [Theory]
  [InlineData(HttpStatusCode.NotFound)]
  [InlineData(HttpStatusCode.Forbidden)]
  public async Task CommitTitle_DocumentGoneOrAccessLost_LocksTheFields(HttpStatusCode status)
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Mine";
    _api.Setup(a => a.UpdateBundlePropertiesAsync(BundleId, 3, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("no", status));

    await properties.CommitTitleCommand.ExecuteAsync(null);

    Assert.True(properties.IsLocked);
    Assert.False(properties.CanChange);
    Assert.False(properties.IsEditingTitle);
    Assert.Equal(DocumentPropertiesViewModel.LostAccessMessage, properties.ErrorText);
    Assert.Equal(DocumentPropertiesViewModel.LostAccessMessage, properties.EditTitleTooltip);
    Assert.False(properties.CanRetry);
  }

  [Fact]
  public async Task CommitTitle_NetworkError_KeepsTheTextAndRetrySavesAgain()
  {
    DocumentPropertiesViewModel properties = await EditingAsync(Details(title: "Lease", version: 3));
    properties.TitleText = "Mine";
    _api.Setup(a => a.UpdateBundlePropertiesAsync(BundleId, 3, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached.", (HttpStatusCode?)null));

    await properties.CommitTitleCommand.ExecuteAsync(null);

    Assert.Equal("The API cannot be reached.", properties.ErrorText);
    Assert.True(properties.CanRetry);
    Assert.True(properties.IsEditingTitle);
    Assert.Equal("Mine", properties.TitleText);

    AnswerSave(3, Props(4, "Mine"));
    await properties.RetryCommand.ExecuteAsync(null);

    Assert.Null(properties.ErrorText);
    Assert.Equal("Mine", properties.StoredTitle);
  }

  // UI-38: Details stays open under an unfinished edit.
  [Fact]
  public async Task HasUnfinishedEdit_TitleEditedAndSaved_IsTrueUntilTheSaveIsAnswered()
  {
    DocumentPropertiesViewModel properties = Create(Details(title: "Lease", version: 3));
    Assert.False(properties.HasUnfinishedEdit);
    AnswerDetails(Details(title: "Lease", version: 3));
    await properties.StartEditTitleCommand.ExecuteAsync(null);
    Assert.True(properties.HasUnfinishedEdit);
    properties.TitleText = "Mine";
    TaskCompletionSource<BundlePropertiesSave> answer = new();
    _api.Setup(a => a.UpdateBundlePropertiesAsync(BundleId, 3, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>())).Returns(answer.Task);

    Task saving = properties.CommitTitleCommand.ExecuteAsync(null);
    Assert.True(properties.HasUnfinishedEdit);
    answer.SetResult(new BundlePropertiesSave(Props(4, "Mine"), IsConflict: false));
    await saving;

    Assert.True(properties.CanUndo);
    Assert.False(properties.HasUnfinishedEdit);
  }

  [Fact]
  public async Task HasUnfinishedEdit_SaveFailed_IsTrueUntilTheRetryWorks()
  {
    DocumentPropertiesViewModel properties = Create(Details(version: 3));
    _api.Setup(a => a.UpdateBundlePropertiesAsync(BundleId, 3, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached.", (HttpStatusCode?)null));

    await properties.SetDocumentTypeCommand.ExecuteAsync(new DocumentTypeChoice(Contract.Id, Contract.Name));
    Assert.True(properties.CanRetry);
    Assert.False(properties.IsEditingTitle);
    Assert.True(properties.HasUnfinishedEdit);

    AnswerSave(3, Props(4, null, Contract));
    await properties.RetryCommand.ExecuteAsync(null);
    Assert.False(properties.HasUnfinishedEdit);
  }

  [Fact]
  public async Task AddTag_AccessLost_LocksTheFields()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    _api.Setup(a => a.AddBundleTagAsync(BundleId, Finance.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("no", HttpStatusCode.NotFound));

    await properties.AddTagCommand.ExecuteAsync(Finance);

    Assert.True(properties.IsLocked);
    Assert.Empty(properties.Tags);
  }

  [Fact]
  public async Task ReloadAsync_AccessLost_LocksTheFields()
  {
    DocumentPropertiesViewModel properties = Create(Details());
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("gone", HttpStatusCode.NotFound));

    await properties.ReloadAsync();

    Assert.True(properties.IsLocked);
  }

  [Fact]
  public async Task ReloadAsync_ServerError_KeepsTheValuesShown()
  {
    DocumentPropertiesViewModel properties = Create(Details(title: "Lease"));
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("down", HttpStatusCode.InternalServerError));

    await properties.ReloadAsync();

    Assert.False(properties.IsLocked);
    Assert.Equal("Lease", properties.StoredTitle);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new DocumentPropertiesViewModel(null!, BundleId, TimeProvider.System, TimeZoneInfo.Utc)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new DocumentPropertiesViewModel(_api.Object, BundleId, null!, TimeZoneInfo.Utc)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new DocumentPropertiesViewModel(_api.Object, BundleId, TimeProvider.System, null!)); // null! tests the guard.
  }

  [Fact]
  public async Task OpenTagPickerForSeveral_TagPicked_StaysOpenUntilEnterInTheEmptyBox()
  {
    DocumentPropertiesViewModel properties = Create(Details("Lease"));
    AnswerAddable([Finance, Legal], null);
    await properties.OpenTagPickerForSeveralCommand.ExecuteAsync(null);
    properties.TagPicker.FilterText = "fin";

    await properties.TagPicker.CommitCommand.ExecuteAsync(null);

    Assert.True(properties.IsTagPickerOpen);
    Assert.Equal(string.Empty, properties.TagPicker.FilterText);
    Assert.Equal(["Legal"], properties.TagPicker.Matches.Select(t => t.Name));
    await properties.TagPicker.CommitCommand.ExecuteAsync(null);
    Assert.False(properties.IsTagPickerOpen);
    Assert.Equal(["Finance"], properties.Tags.Select(t => t.Name));
  }

  [Fact]
  public async Task OpenTagPicker_EnterInTheEmptyBox_AddsTheFirstTagAndCloses()
  {
    DocumentPropertiesViewModel properties = Create(Details("Lease"));
    AnswerAddable([Finance, Legal], null);
    await properties.OpenTagPickerCommand.ExecuteAsync(null);

    await properties.TagPicker.CommitCommand.ExecuteAsync(null);

    Assert.False(properties.IsTagPickerOpen);
    Assert.Equal(["Finance"], properties.Tags.Select(t => t.Name));
  }

  [Fact]
  public async Task CommitType_TypedText_SavesTheFirstMatchAndNothingWhenEmpty()
  {
    DocumentPropertiesViewModel properties = Create(Details("Lease"));
    AnswerDetails(Details("Lease"));
    AnswerTypes(new DocumentTypeSummary(Contract.Id, "Contract", null, false), new DocumentTypeSummary(Invoice.Id, "Invoice", null, false));
    AnswerSave(1, Props(2, null, Invoice));
    await properties.OpenTypePickerCommand.ExecuteAsync(null);

    await properties.CommitTypeCommand.ExecuteAsync(null);
    VerifyNoSave();
    Assert.True(properties.IsTypePickerOpen);
    properties.TypeFilterText = "inv";
    await properties.CommitTypeCommand.ExecuteAsync(null);

    Assert.False(properties.IsTypePickerOpen);
    Assert.Equal("Invoice", properties.DocumentTypeText);
  }

  private DocumentPropertiesViewModel Create(BundleDetails details)
  {
    DocumentPropertiesViewModel properties = new(_api.Object, BundleId, _time, TimeZoneInfo.Utc);
    properties.Load(details);
    return properties;
  }

  private async Task<DocumentPropertiesViewModel> EditingAsync(BundleDetails details)
  {
    DocumentPropertiesViewModel properties = Create(details);
    AnswerDetails(details);
    await properties.StartEditTitleCommand.ExecuteAsync(null);
    return properties;
  }

  private void AnswerDetails(BundleDetails details) =>
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(details);

  private void AnswerSave(long version, BundleProperties saved) =>
    _api.Setup(a => a.UpdateBundlePropertiesAsync(BundleId, version, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(saved, IsConflict: false));

  private void AnswerConflict(long version, BundleProperties current) =>
    _api.Setup(a => a.UpdateBundlePropertiesAsync(BundleId, version, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(current, IsConflict: true));

  private void AnswerTypes(params DocumentTypeSummary[] types) =>
    _api.Setup(a => a.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>(types, "d"));

  private void AnswerAddable(TagSummary[] tags, string? reason) =>
    _api.Setup(a => a.GetAddableTagsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags(tags, reason));

  private void VerifyNoSave() =>
    _api.Verify(a => a.UpdateBundlePropertiesAsync(It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()), Times.Never);

  private static BundleProperties Props(long version, string? title, BundleDocumentType? type = null, string? changedBy = "You") =>
    new(version, title, type, At, changedBy);

  private static BundleTag Tag(TagSummary tag, bool canRemove = true) => new(tag.Id, tag.Name, tag.Color, tag.Archived, canRemove);

  private static BundleDetails Details(
    string? title = null,
    BundleDocumentType? type = null,
    BundleTag[]? tags = null,
    long version = 1,
    string? changedBy = null,
    bool canEdit = true) =>
    new(
      BundleId,
      10423,
      null,
      title ?? "Document 10423 · Lease.pdf",
      At,
      BundleDetails.CreatedByYou,
      2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 100, 2)],
      new PageTextCounts(2, 0, 0),
      new AccessSummary(1, 0, 0, 0),
      Title: title,
      DocumentType: type,
      Tags: tags,
      PropertiesVersion: version,
      PropertiesChangedAt: changedBy is null ? null : At,
      PropertiesChangedBy: changedBy,
      CanEdit: canEdit);
}