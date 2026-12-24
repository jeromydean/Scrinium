using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5 slice 5: bulk Tag and Set type on the selected results, with the result line, the failure list and Undo.
public sealed class BulkEditViewModelTests
{
  private static readonly TagSummary Finance = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "blue", null, false);
  private static readonly TagSummary Legal = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a2"), "Legal", "indigo", null, false);
  private static readonly TagSummary Urgent = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a3"), "Urgent", "red", null, false);
  private static readonly DocumentTypeSummary Contract = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b1"), "Contract", null, false);
  private static readonly DocumentTypeSummary Invoice = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b2"), "Invoice", null, false);
  private static readonly Guid First = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid Second = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c2");
  private static readonly Guid Third = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c3");

  private readonly FakeTimeProvider _time = new();
  private readonly Mock<IScriniumApiClient> _api = new();

  [Fact]
  public async Task OpenTagPopup_Selection_TicksEachTagByHowManySelectedDocumentsHaveIt()
  {
    SearchViewModel search = await SelectedAsync(First, Second);

    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);

    Assert.True(search.Bulk.IsTagPopupOpen);
    Assert.Equal(["Finance", "Legal", "Urgent"], search.Bulk.TagOptions.Select(o => o.Tag.Name));
    Assert.Equal([null, true, false], search.Bulk.TagOptions.Select(o => o.IsChecked));
    Assert.Equal("on 1 of 2", Option(search, Finance).StateText);
    Assert.True(search.Bulk.TagPicker.CanCreate);
  }

  [Fact]
  public void Toggle_PartlyApplied_CyclesTickedUntickedAndBackToPartly()
  {
    BulkTagOption option = new(Finance, 1, 2);

    option.ToggleCommand.Execute(null);
    Assert.Equal((true, true, false, "add"), (option.IsChecked, option.Adds, option.Removes, option.StateText));
    option.ToggleCommand.Execute(null);
    Assert.Equal((false, false, true, "remove"), (option.IsChecked, option.Adds, option.Removes, option.StateText));
    option.ToggleCommand.Execute(null);

    Assert.Null(option.IsChecked);
    Assert.False(option.Adds || option.Removes);
  }

  [Fact]
  public void Toggle_OnNone_CyclesBetweenTickedAndUnticked()
  {
    BulkTagOption option = new(Urgent, 0, 2);

    option.ToggleCommand.Execute(null);
    option.ToggleCommand.Execute(null);

    Assert.False(option.IsChecked);
    Assert.False(option.Removes);
  }

  [Fact]
  public async Task ApplyTags_PartlyRefused_SendsTheChangesShowsTheResultAndUpdatesOnlyTheChangedRows()
  {
    SearchViewModel search = await SelectedAsync(First, Second);
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    Option(search, Urgent).ToggleCommand.Execute(null);
    Option(search, Legal).ToggleCommand.Execute(null);
    _api.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([
        new BulkTagsResult(First, BulkOutcome.Changed, [Urgent.Id], [Legal.Id], null),
        new BulkTagsResult(Second, BulkOutcome.Forbidden, [], [], "You need Write on this document"),
      ]);

    await search.Bulk.ApplyTagsCommand.ExecuteAsync(null);

    _api.Verify(c => c.ChangeTagsAsync(
      It.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { First, Second })),
      It.Is<IReadOnlyList<Guid>>(add => add.SequenceEqual(new[] { Urgent.Id })),
      It.Is<IReadOnlyList<Guid>>(remove => remove.SequenceEqual(new[] { Legal.Id })),
      It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(search.Bulk.IsTagPopupOpen);
    Assert.Equal("Changed the tags of 1 document", search.Bulk.ResultText);
    Assert.Equal("1 couldn't be changed", search.Bulk.FailureText);
    Assert.Equal(new BulkFailure("Document 2", "You need Write on this document"), Assert.Single(search.Bulk.Failures));
    Assert.True(search.Bulk.CanUndo);
    Assert.Equal(["Finance", "Urgent"], TagNames(Row(search, First)));
    Assert.Equal(["Legal"], TagNames(Row(search, Second)));
  }

  [Fact]
  public async Task Undo_AfterTagging_ReversesExactlyWhatChanged()
  {
    SearchViewModel search = await SelectedAsync(First, Second);
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    Option(search, Urgent).ToggleCommand.Execute(null);
    _api.Setup(c => c.ChangeTagsAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.Count == 2), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([
        new BulkTagsResult(First, BulkOutcome.Changed, [Urgent.Id], [], null),
        new BulkTagsResult(Second, BulkOutcome.Changed, [Urgent.Id], [], null),
      ]);
    _api.Setup(c => c.ChangeTagsAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.Count == 2 && ids.Contains(First) && ids.Contains(Second)), It.Is<IReadOnlyList<Guid>>(add => add.Count == 0), It.Is<IReadOnlyList<Guid>>(remove => remove.SequenceEqual(new[] { Urgent.Id })), It.IsAny<CancellationToken>()))
      .ReturnsAsync([
        new BulkTagsResult(First, BulkOutcome.Changed, [], [Urgent.Id], null),
        new BulkTagsResult(Second, BulkOutcome.Changed, [], [Urgent.Id], null),
      ]);
    await search.Bulk.ApplyTagsCommand.ExecuteAsync(null);
    Assert.Equal("Tagged 2 documents", search.Bulk.ResultText);

    await search.Bulk.UndoCommand.ExecuteAsync(null);

    _api.Verify(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.Is<IReadOnlyList<Guid>>(add => add.Count == 0), It.Is<IReadOnlyList<Guid>>(remove => remove.SequenceEqual(new[] { Urgent.Id })), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Undid the change to 2 documents", search.Bulk.ResultText);
    Assert.False(search.Bulk.CanUndo);
    Assert.Equal(["Finance", "Legal"], TagNames(Row(search, First)));
    Assert.Equal(["Legal"], TagNames(Row(search, Second)));
  }

  [Fact]
  public async Task ApplyTags_NothingChanged_SendsNothing()
  {
    SearchViewModel search = await SelectedAsync(First, Second);
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);

    await search.Bulk.ApplyTagsCommand.ExecuteAsync(null);

    _api.Verify(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.False(search.Bulk.HasResult);
  }

  [Fact]
  public async Task TagPicker_TagPickedInTheTextBox_IsTickedToBeAdded()
  {
    SearchViewModel search = await SelectedAsync(First, Second);
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    search.Bulk.TagPicker.FilterText = "urg";
    Assert.Equal(["Urgent"], search.Bulk.TagOptions.Select(o => o.Tag.Name));

    await search.Bulk.TagPicker.CommitCommand.ExecuteAsync(null);

    Assert.True(Option(search, Urgent).Adds);
    Assert.Equal(3, search.Bulk.TagOptions.Count);
  }

  [Fact]
  public async Task ChooseType_SomeGone_SetsItShowsTheResultAndUndoPutsEachBackGroupedByType()
  {
    SearchViewModel search = await SelectedAsync(First, Second, Third);
    await search.Bulk.OpenTypePopupCommand.ExecuteAsync(null);
    Assert.Equal(["No type", "Contract", "Invoice"], search.Bulk.TypeChoices.Select(t => t.Name));
    _api.Setup(c => c.SetDocumentTypeAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.Count == 3), Invoice.Id, It.IsAny<CancellationToken>()))
      .ReturnsAsync([
        new BulkTypeResult(First, BulkOutcome.Changed, Contract.Id, null),
        new BulkTypeResult(Second, BulkOutcome.Changed, null, null),
        new BulkTypeResult(Third, BulkOutcome.NotFound, null, null),
      ]);
    _api.Setup(c => c.SetDocumentTypeAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyList<Guid> ids, Guid? _, CancellationToken _) => [new BulkTypeResult(ids[0], BulkOutcome.Changed, Invoice.Id, null)]);

    await search.Bulk.ChooseTypeCommand.ExecuteAsync(search.Bulk.TypeChoices.Single(t => t.Id == Invoice.Id));

    Assert.Equal("Set the type of 2 documents", search.Bulk.ResultText);
    Assert.Equal(new BulkFailure("Document 3", BulkEditViewModel.NotFoundReason), Assert.Single(search.Bulk.Failures));
    Assert.Equal("Invoice", Row(search, First).DocumentTypeName);
    Assert.Equal("Invoice", Row(search, Second).DocumentTypeName);

    await search.Bulk.UndoCommand.ExecuteAsync(null);

    _api.Verify(c => c.SetDocumentTypeAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { First })), Contract.Id, It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(c => c.SetDocumentTypeAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { Second })), null, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Contract", Row(search, First).DocumentTypeName);
    Assert.Null(Row(search, Second).DocumentTypeName);
  }

  [Fact]
  public async Task ChooseType_NoType_SaysClearedAndSendsNull()
  {
    SearchViewModel search = await SelectedAsync(First);
    await search.Bulk.OpenTypePopupCommand.ExecuteAsync(null);
    _api.Setup(c => c.SetDocumentTypeAsync(It.IsAny<IReadOnlyList<Guid>>(), null, It.IsAny<CancellationToken>()))
      .ReturnsAsync([new BulkTypeResult(First, BulkOutcome.Changed, Contract.Id, null)]);

    await search.Bulk.ChooseTypeCommand.ExecuteAsync(DocumentTypeChoice.None);

    Assert.Equal("Cleared the type of 1 document", search.Bulk.ResultText);
    Assert.Null(Row(search, First).DocumentTypeName);
  }

  [Fact]
  public async Task ApplyTags_ApiFails_ShowsTheErrorAndCanNotUndo()
  {
    SearchViewModel search = await SelectedAsync(First);
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    Option(search, Urgent).ToggleCommand.Execute(null);
    _api.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The server could not be reached."));

    await search.Bulk.ApplyTagsCommand.ExecuteAsync(null);

    Assert.Equal("The server could not be reached.", search.Bulk.ErrorText);
    Assert.False(search.Bulk.CanUndo);
    Assert.False(search.Bulk.IsBusy);
  }

  [Fact]
  public async Task ShowFailures_AfterRefusals_OpensTheList()
  {
    SearchViewModel search = await SelectedAsync(First);
    await search.Bulk.OpenTypePopupCommand.ExecuteAsync(null);
    _api.Setup(c => c.SetDocumentTypeAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new BulkTypeResult(First, BulkOutcome.Forbidden, null, null)]);
    await search.Bulk.ChooseTypeCommand.ExecuteAsync(search.Bulk.TypeChoices[1]);

    search.Bulk.ShowFailuresCommand.Execute(null);

    Assert.True(search.Bulk.IsFailureListOpen);
    Assert.Equal(DocumentPropertiesViewModel.ReadOnlyReason, search.Bulk.Failures[0].Reason);
    Assert.Equal(BulkEditViewModel.NothingChangedText, search.Bulk.ResultText);
  }

  [Theory]
  [InlineData(true, false, 3, "Tagged 3 documents")]
  [InlineData(false, true, 1, "Untagged 1 document")]
  [InlineData(true, true, 1200, "Changed the tags of 1,200 documents")]
  [InlineData(true, false, 0, BulkEditViewModel.NothingChangedText)]
  public void DescribeTagResult_Change_SaysWhatHappened(bool added, bool removed, int changed, string expected)
  {
    Assert.Equal(expected, BulkEditViewModel.DescribeTagResult(added, removed, changed));
  }

  [Fact]
  public async Task ClearSelection_AfterAResult_ForgetsIt()
  {
    SearchViewModel search = await SelectedAsync(First);
    await search.Bulk.OpenTypePopupCommand.ExecuteAsync(null);
    _api.Setup(c => c.SetDocumentTypeAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new BulkTypeResult(First, BulkOutcome.Changed, null, null)]);
    await search.Bulk.ChooseTypeCommand.ExecuteAsync(search.Bulk.TypeChoices[1]);

    search.ClearSelectionCommand.Execute(null);

    Assert.False(search.Bulk.HasResult);
    Assert.False(search.Bulk.CanUndo);
  }

  private static BulkTagOption Option(SearchViewModel search, TagSummary tag) => search.Bulk.TagOptions.Single(o => o.Tag.Id == tag.Id);

  private static SearchResultItem Row(SearchViewModel search, Guid bundleId) => search.Results.Single(r => r.BundleId == bundleId);

  private static List<string> TagNames(SearchResultItem row) => row.Tags.Select(t => t.Name).Order(StringComparer.Ordinal).ToList();

  // Three results: the first has Finance and Legal and the type Contract, the second Legal, the third nothing.
  private async Task<SearchViewModel> SelectedAsync(params Guid[] selected)
  {
    _api.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([Finance, Legal, Urgent], "t1"));
    _api.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([Contract, Invoice], "d1"));
    List<SearchHit> hits =
    [
      new(First, First, 1, 1, Title: "Document 1", DocumentType: new HitDocumentType(Contract.Id, Contract.Name), Tags: [new HitTag(Finance.Id, Finance.Name, Finance.Color), new HitTag(Legal.Id, Legal.Name, Legal.Color)]),
      new(Second, Second, 1, 2, Title: "Document 2", Tags: [new HitTag(Legal.Id, Legal.Name, Legal.Color)]),
      new(Third, Third, 1, 3, Title: "Document 3"),
    ];
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(3, 0, 50, hits));
    SearchViewModel search = new(_api.Object, _time, new MetadataLists(_api.Object, _time), TestPreferences.Service()) { Query = "invoice" };
    await search.SearchCommand.ExecuteAsync(null);
    foreach (Guid id in selected)
    {
      search.ToggleSelection(Row(search, id), extendRange: false);
    }

    return search;
  }
}