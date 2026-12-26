using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-31: tagging and typing results from the keyboard: the picker of one result, the last used tag, and Undo.
public sealed class ResultTaggingViewModelTests
{
  private static readonly TagSummary Finance = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "blue", null, false);
  private static readonly TagSummary Legal = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a2"), "Legal", "indigo", null, false);
  private static readonly TagSummary Coding = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1"), "Coding", "teal", null, false, TagKinds.Access);
  private static readonly DocumentTypeSummary Contract = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b1"), "Contract", null, false);
  private static readonly DocumentTypeSummary Invoice = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b2"), "Invoice", null, false);
  private static readonly Guid First = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid Second = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c2");

  private readonly FakeTimeProvider _time = new();
  private readonly Mock<IScriniumApiClient> _api = new();

  [Fact]
  public async Task TagTargets_NothingTicked_OpensThePickerOfTheFocusedResult()
  {
    SearchViewModel search = await SearchedAsync();

    await search.TagTargetsCommand.ExecuteAsync(search.Results[1]);

    Assert.True(search.Tagging.IsOpen);
    Assert.Equal("Tag \u201CDocument 2\u201D", search.Tagging.Heading);
    Assert.Equal(["Finance", "Legal"], search.Tagging.TagPicker.Matches.Select(t => t.Name));
    Assert.False(search.Bulk.IsTagPopupOpen);
    _api.Verify(c => c.GetAddableTagsAsync(Second, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task TagTargets_ResultsTicked_OpensTheBulkListInstead()
  {
    SearchViewModel search = await SearchedAsync();
    search.ToggleSelection(search.Results[0], extendRange: false);

    await search.TagTargetsCommand.ExecuteAsync(search.Results[1]);

    Assert.True(search.Bulk.IsTagPopupOpen);
    Assert.False(search.Tagging.IsOpen);
  }

  [Fact]
  public async Task TagTargets_NoFocusedResult_OpensNothing()
  {
    SearchViewModel search = await SearchedAsync();

    await search.TagTargetsCommand.ExecuteAsync(null);

    Assert.False(search.Tagging.IsOpen || search.Bulk.IsTagPopupOpen);
  }

  [Fact]
  public async Task Commit_TwoTags_AddsBothAndStaysOpenUntilEnterInTheEmptyBox()
  {
    SearchViewModel search = await SearchedAsync();
    AnswerChanges();
    await search.TagTargetsCommand.ExecuteAsync(search.Results[0]);
    TagPickerViewModel picker = search.Tagging.TagPicker;

    picker.FilterText = "fin";
    await picker.CommitCommand.ExecuteAsync(null);
    Assert.True(search.Tagging.IsOpen);
    Assert.Equal(string.Empty, picker.FilterText);
    Assert.Equal(["Legal"], picker.Matches.Select(t => t.Name));
    picker.FilterText = "leg";
    await picker.CommitCommand.ExecuteAsync(null);
    await search.Tagging.PendingChange;
    await picker.CommitCommand.ExecuteAsync(null);

    Assert.False(search.Tagging.IsOpen);
    Assert.Equal(["Finance", "Legal"], search.Results[0].Tags.Select(t => t.Name).Order(StringComparer.Ordinal));
    Assert.Equal("Added \u201CLegal\u201D to \u201CDocument 1\u201D", search.Bulk.ResultText);
    VerifyAdded(First, Finance, Times.Once());
    VerifyAdded(First, Legal, Times.Once());
  }

  [Fact]
  public async Task Commit_WhileTheFirstTagIsStillSaved_SendsTheSecondAfterItAndKeepsTypedText()
  {
    SearchViewModel search = await SearchedAsync();
    TaskCompletionSource<IReadOnlyList<BulkTagsResult>> saving = new();
    _api.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.Is<IReadOnlyList<Guid>>(a => a.Contains(Finance.Id)), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .Returns(saving.Task);
    _api.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.Is<IReadOnlyList<Guid>>(a => a.Contains(Legal.Id)), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new BulkTagsResult(First, BulkOutcome.Changed, [Legal.Id], [], null)]);
    await search.TagTargetsCommand.ExecuteAsync(search.Results[0]);
    TagPickerViewModel picker = search.Tagging.TagPicker;
    picker.FilterText = "fin";
    await picker.CommitCommand.ExecuteAsync(null);

    picker.FilterText = "leg";
    await picker.CommitCommand.ExecuteAsync(null);
    picker.FilterText = "nex";
    VerifyAdded(First, Legal, Times.Never());
    saving.SetResult([new BulkTagsResult(First, BulkOutcome.Changed, [Finance.Id], [], null)]);
    await search.Tagging.PendingChange;

    VerifyAdded(First, Legal, Times.Once());
    Assert.Equal("nex", picker.FilterText);
  }

  [Theory]
  [InlineData(AddableTags.NotAllowed, DocumentPropertiesViewModel.ReadOnlyReason)]
  [InlineData(AddableTags.AllApplied, DocumentPropertiesViewModel.AllAppliedReason)]
  [InlineData(AddableTags.NoTags, DocumentPropertiesViewModel.NoTagsReason)]
  public async Task TagTargets_NothingCanBeAdded_ShowsWhyAndOpensNothing(string reason, string expected)
  {
    SearchViewModel search = await SearchedAsync();
    _api.Setup(c => c.GetAddableTagsAsync(First, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([], reason));

    await search.TagTargetsCommand.ExecuteAsync(search.Results[0]);

    Assert.False(search.Tagging.IsOpen);
    Assert.Equal(expected, search.Bulk.ErrorText);
    Assert.True(search.Bulk.HasOutcome);
  }

  [Fact]
  public async Task TagTargets_ApiFails_ShowsTheError()
  {
    SearchViewModel search = await SearchedAsync();
    _api.Setup(c => c.GetAddableTagsAsync(First, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The server could not be reached."));

    await search.TagTargetsCommand.ExecuteAsync(search.Results[0]);

    Assert.False(search.Tagging.IsOpen);
    Assert.Equal("The server could not be reached.", search.Bulk.ErrorText);
  }

  [Fact]
  public async Task Open_AnotherResultBeforeTheAnswer_ShowsOnlyTheSecond()
  {
    SearchViewModel search = await SearchedAsync();
    TaskCompletionSource<AddableTags> slow = new();
    _api.Setup(c => c.GetAddableTagsAsync(First, It.IsAny<CancellationToken>())).Returns(slow.Task);

    Task first = search.TagTargetsCommand.ExecuteAsync(search.Results[0]);
    await search.TagTargetsCommand.ExecuteAsync(search.Results[1]);
    slow.SetResult(new AddableTags([Finance], null));
    await first;

    Assert.Equal("Tag \u201CDocument 2\u201D", search.Tagging.Heading);
    Assert.True(search.Tagging.IsOpen);
  }

  [Fact]
  public async Task Close_BeforeTheAnswer_StaysClosed()
  {
    SearchViewModel search = await SearchedAsync();
    TaskCompletionSource<AddableTags> slow = new();
    _api.Setup(c => c.GetAddableTagsAsync(First, It.IsAny<CancellationToken>())).Returns(slow.Task);

    Task opening = search.TagTargetsCommand.ExecuteAsync(search.Results[0]);
    await search.SearchCommand.ExecuteAsync(null);
    slow.SetResult(new AddableTags([Finance], null));
    await opening;

    Assert.False(search.Tagging.IsOpen);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task Commit_AccessTag_AsksFirstAndOpensThePickerAgainOnlyAfterTheChange(bool confirm)
  {
    SearchViewModel search = await SearchedAsync();
    AnswerChanges();
    _api.Setup(c => c.GetAddableTagsAsync(First, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([Coding], null));
    _api.Setup(c => c.GetBulkTagEffectAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new AccessTagEffectLine("gets", "Engineering gets Write while this tag is on", false, "Engineering", "write", 1)]);
    await search.TagTargetsCommand.ExecuteAsync(search.Results[0]);
    search.Tagging.TagPicker.FilterText = "cod";

    await search.Tagging.TagPicker.CommitCommand.ExecuteAsync(null);
    Assert.True(search.Bulk.Notice.IsOpen);
    Assert.False(search.Tagging.IsOpen);
    (confirm ? search.Bulk.Notice.ConfirmCommand : search.Bulk.Notice.CancelCommand).Execute(null);
    await search.Tagging.PendingChange;

    Assert.Equal(confirm, search.Tagging.IsOpen);
    VerifyAdded(First, Coding, confirm ? Times.Once() : Times.Never());
  }

  [Fact]
  public async Task Commit_Refused_ShowsTheServersReason()
  {
    SearchViewModel search = await SearchedAsync();
    _api.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new BulkTagsResult(First, BulkOutcome.Forbidden, [], [], "You need Write on this document")]);
    await search.TagTargetsCommand.ExecuteAsync(search.Results[0]);

    await search.Tagging.TagPicker.PickCommand.ExecuteAsync(Finance);
    await search.Tagging.PendingChange;

    Assert.Equal(BulkEditViewModel.NothingChangedText, search.Bulk.ResultText);
    Assert.Equal("You need Write on this document", search.Bulk.OnlyFailureReason);
    Assert.False(search.Bulk.CanUndo);
    Assert.Null(search.Bulk.LastTag);
  }

  [Fact]
  public async Task AddLastTag_AfterATag_AddsItToTheNextResult()
  {
    SearchViewModel search = await SearchedAsync();
    AnswerChanges();
    await search.TagTargetsCommand.ExecuteAsync(search.Results[0]);
    await search.Tagging.TagPicker.PickCommand.ExecuteAsync(Legal);

    await search.AddLastTagCommand.ExecuteAsync(search.Results[1]);

    VerifyAdded(Second, Legal, Times.Once());
    Assert.Equal(["Legal"], search.Results[1].Tags.Select(t => t.Name));
  }

  [Fact]
  public async Task AddLastTag_NoTagUsedYet_SaysSoAndSendsNothing()
  {
    SearchViewModel search = await SearchedAsync();

    await search.AddLastTagCommand.ExecuteAsync(search.Results[0]);

    Assert.Equal(BulkEditViewModel.NoLastTagText, search.Bulk.ErrorText);
    VerifyAdded(First, Legal, Times.Never());
  }

  [Fact]
  public async Task Undo_AfterTaggingOneResult_RemovesTheTagAgain()
  {
    SearchViewModel search = await SearchedAsync();
    AnswerChanges();
    await search.TagTargetsCommand.ExecuteAsync(search.Results[0]);
    await search.Tagging.TagPicker.PickCommand.ExecuteAsync(Finance);

    await search.Bulk.UndoCommand.ExecuteAsync(null);

    Assert.Empty(search.Results[0].Tags);
    Assert.False(search.Bulk.CanUndo);
  }

  [Fact]
  public async Task SetTypeOfTargets_FocusedResult_EnterSetsTheFirstMatch()
  {
    SearchViewModel search = await SearchedAsync();
    AnswerTypeChange(First);

    await search.SetTypeOfTargetsCommand.ExecuteAsync(search.Results[0]);
    Assert.Equal(["No type", "Contract", "Invoice"], search.Bulk.TypeChoices.Select(c => c.Name));
    search.Bulk.TypeFilterText = "inv";
    Assert.Equal(["Invoice"], search.Bulk.TypeChoices.Select(c => c.Name));
    await search.Bulk.CommitTypeCommand.ExecuteAsync(null);

    Assert.False(search.Bulk.IsTypePopupOpen);
    Assert.Equal("Invoice", search.Results[0].DocumentTypeName);
    Assert.Null(search.Results[1].DocumentTypeName);
    Assert.Equal("Set the type of \u201CDocument 1\u201D to Invoice", search.Bulk.ResultText);
  }

  [Fact]
  public async Task CommitType_EmptyBox_ChangesNothing()
  {
    SearchViewModel search = await SearchedAsync();
    await search.SetTypeOfTargetsCommand.ExecuteAsync(search.Results[0]);

    await search.Bulk.CommitTypeCommand.ExecuteAsync(null);

    Assert.True(search.Bulk.IsTypePopupOpen);
    _api.Verify(c => c.SetDocumentTypeAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SetTypeOfTargets_ResultsTicked_ChangesTheTickedOnes()
  {
    SearchViewModel search = await SearchedAsync();
    AnswerTypeChange(Second);
    search.ToggleSelection(search.Results[1], extendRange: false);

    await search.SetTypeOfTargetsCommand.ExecuteAsync(search.Results[0]);
    search.Bulk.TypeFilterText = "contract";
    await search.Bulk.CommitTypeCommand.ExecuteAsync(null);

    _api.Verify(c => c.SetDocumentTypeAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { Second })), Contract.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Set the type of 1 document", search.Bulk.ResultText);
  }

  [Fact]
  public async Task BulkTagPicker_EnterInTheEmptyBox_AppliesTheTickedTags()
  {
    SearchViewModel search = await SearchedAsync();
    AnswerChanges();
    search.ToggleSelection(search.Results[0], extendRange: false);
    await search.TagTargetsCommand.ExecuteAsync(null);
    search.Bulk.TagPicker.FilterText = "leg";
    await search.Bulk.TagPicker.CommitCommand.ExecuteAsync(null);

    await search.Bulk.TagPicker.CommitCommand.ExecuteAsync(null);

    Assert.False(search.Bulk.IsTagPopupOpen);
    VerifyAdded(First, Legal, Times.Once());
    Assert.Equal(Legal, search.Bulk.LastTag);
  }

  [Fact]
  public void DocumentTypeChoice_FirstMatch_PrefersATypeOverNoType()
  {
    DocumentTypeSummary notice = new(Guid.NewGuid(), "Notice", null, false);

    Assert.Equal("Notice", DocumentTypeChoice.FirstMatch(DocumentTypeChoice.Matching([Contract, notice], "no"), "no")?.Name);
    Assert.Same(DocumentTypeChoice.None, DocumentTypeChoice.FirstMatch(DocumentTypeChoice.Matching([Contract], "no t"), "no t"));
    Assert.Null(DocumentTypeChoice.FirstMatch(DocumentTypeChoice.Matching([Contract], " "), " "));
    Assert.Null(DocumentTypeChoice.FirstMatch(DocumentTypeChoice.Matching([Contract], "xyz"), "xyz"));
  }

  [Theory]
  [InlineData(0, 0, null)]
  [InlineData(3, 3, null)]
  [InlineData(100, 100, null)]
  [InlineData(101, 100, SearchViewModel.SelectionLimitMessage)]
  public async Task SelectAll_LoadedResults_TicksUpToTheLimit(int loaded, int ticked, string? note)
  {
    SearchViewModel search = await SearchedAsync(loaded);

    search.SelectAllCommand.Execute(null);

    Assert.Equal(ticked, search.SelectionCount);
    Assert.Equal(ticked, search.SelectedItems.Count);
    Assert.Equal(note, search.SelectionNote);
  }

  private void VerifyAdded(Guid bundleId, TagSummary tag, Times times) =>
    _api.Verify(c => c.ChangeTagsAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { bundleId })), It.Is<IReadOnlyList<Guid>>(add => add.SequenceEqual(new[] { tag.Id })), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()), times);

  private void AnswerChanges() =>
    _api.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyList<Guid> ids, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove, CancellationToken _) =>
        ids.Select(id => new BulkTagsResult(id, BulkOutcome.Changed, add, remove, null)).ToList());

  private void AnswerTypeChange(Guid bundleId) =>
    _api.Setup(c => c.SetDocumentTypeAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new BulkTypeResult(bundleId, BulkOutcome.Changed, null, null)]);

  private async Task<SearchViewModel> SearchedAsync(int count = 2)
  {
    _api.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([Finance, Legal, Coding], "t1"));
    _api.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([Contract, Invoice], "d1"));
    _api.Setup(c => c.GetAddableTagsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([Legal, Finance], null, CanCreate: true));
    List<SearchHit> hits = [.. Enumerable.Range(1, count).Select(i =>
    {
      Guid id = i == 1 ? First : i == 2 ? Second : Guid.NewGuid();
      return new SearchHit(id, id, 1, i, Title: "Document " + i);
    })];
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(count, 0, 50, hits));
    SearchViewModel search = new(_api.Object, _time, new MetadataLists(_api.Object, _time), TestPreferences.Service()) { Query = "invoice" };
    await search.SearchCommand.ExecuteAsync(null);
    return search;
  }
}