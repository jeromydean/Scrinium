using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// WORK-1: Status, Assign and Due date on the selected results, with Undo.
public sealed class BulkEditWorkTests
{
  private static readonly StatusSummary Received = new(Guid.NewGuid(), "Received", null, StatusCategories.New, false);
  private static readonly StatusSummary Approved = new(Guid.NewGuid(), "Approved", null, StatusCategories.Done, false);
  private static readonly StatusSummary Signed = new(Guid.NewGuid(), "Signed", null, StatusCategories.Done, false);
  private static readonly DocumentTypeSummary Invoice = new(Guid.NewGuid(), "Invoice", null, false, [Approved.Id, Received.Id]);
  private static readonly DocumentTypeSummary Contract = new(Guid.NewGuid(), "Contract", null, false, [Signed.Id]);
  private static readonly DocumentTypeSummary Letter = new(Guid.NewGuid(), "Letter", null, false);
  private static readonly Guid First = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid Second = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c2");
  private static readonly Guid Third = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c3");
  private static readonly BundleAssignee Dana = new(Guid.NewGuid(), BundleAccessEntry.UserKind, "Dana Smith");

  private readonly FakeTimeProvider _time = new();
  private readonly Mock<IScriniumApiClient> _api = new();

  [Fact]
  public async Task OpenStatusPopup_OneType_ListsItsStatusesInTheTypesOrder()
  {
    SearchViewModel search = await SelectedAsync(First);

    await search.Bulk.OpenStatusPopupCommand.ExecuteAsync(null);

    Assert.True(search.Bulk.IsStatusPopupOpen);
    Assert.Equal(["Approved", "Received", "No status"], search.Bulk.StatusChoices.Select(c => c.Name));
  }

  [Fact]
  public async Task OpenStatusPopup_SeveralTypes_ListsAllTheirStatuses()
  {
    SearchViewModel search = await SelectedAsync(First, Second);

    await search.Bulk.OpenStatusPopupCommand.ExecuteAsync(null);

    Assert.Equal(["Approved", "No status", "Received", "Signed"], search.Bulk.StatusChoices.Select(c => c.Name).Order(StringComparer.Ordinal));
  }

  [Fact]
  public async Task SetStatusOfTargets_FocusedRowWithoutStatuses_SaysSo()
  {
    SearchViewModel search = await SelectedAsync();

    await search.SetStatusOfTargetsCommand.ExecuteAsync(Row(search, Third));

    Assert.False(search.Bulk.IsStatusPopupOpen);
    Assert.Equal(BulkEditViewModel.NoStatusesText, search.Bulk.ErrorText);
  }

  [Fact]
  public async Task ChooseStatus_PartlyRefused_UpdatesTheChangedRowsAndUndoRestoresThem()
  {
    SearchViewModel search = await SelectedAsync(First, Second);
    await search.Bulk.OpenStatusPopupCommand.ExecuteAsync(null);
    Answer(
      BundlePropertiesChange.ForStatus(Approved.Id),
      new BulkPropertiesResult(First, BulkOutcome.Changed, BundlePropertiesChange.ForStatus(Received.Id), null),
      new BulkPropertiesResult(Second, BulkOutcome.Forbidden, null, "This document's type doesn't use this status."));

    await search.Bulk.ChooseStatusCommand.ExecuteAsync(search.Bulk.StatusChoices.Single(c => c.Id == Approved.Id));

    Assert.Equal("Set the status of 1 document to Approved", search.Bulk.ResultText);
    Assert.Equal("This document's type doesn't use this status.", Assert.Single(search.Bulk.Failures).Reason);
    Assert.Equal("Approved", Row(search, First).Status?.Name);
    Assert.False(Row(search, Second).HasStatus);
    Assert.True(search.Filters.IsStatusVisible);

    Answer(BundlePropertiesChange.ForStatus(Received.Id), new BulkPropertiesResult(First, BulkOutcome.Changed, BundlePropertiesChange.ForStatus(Approved.Id), null));
    await search.Bulk.UndoCommand.ExecuteAsync(null);

    Assert.Equal("Received", Row(search, First).Status?.Name);
    Assert.False(search.Bulk.CanUndo);
  }

  [Fact]
  public async Task Assign_SomeMayNotOpen_SaysHowMany()
  {
    SearchViewModel search = await SelectedAsync(First, Second);
    _api.Setup(c => c.SearchAssigneesAsync(First, It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([Dana]);
    await search.Bulk.OpenAssignPopupCommand.ExecuteAsync(null);
    await search.Bulk.AssigneePicker.PendingSearch;
    Assert.Equal(["Nobody", "Dana Smith"], search.Bulk.AssigneePicker.Choices.Select(c => c.Label));
    _api.Setup(c => c.ChangePropertiesAsync(It.IsAny<IReadOnlyList<Guid>>(), BundlePropertiesChange.ForAssignee(Dana.Id), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BulkPropertiesAnswer(
        [
          new BulkPropertiesResult(First, BulkOutcome.Changed, BundlePropertiesChange.ForAssignee(null), null),
          new BulkPropertiesResult(Second, BulkOutcome.Changed, BundlePropertiesChange.ForAssignee(null), null),
        ],
        1));

    await search.Bulk.AssigneePicker.ChooseCommand.ExecuteAsync(search.Bulk.AssigneePicker.Choices[1]);

    Assert.False(search.Bulk.IsAssignPopupOpen);
    Assert.Equal("Set the assignee of 2 documents to Dana Smith. They may not be able to open 1 document", search.Bulk.ResultText);
    Assert.Equal("Dana Smith", Row(search, Second).AssigneeLink?.Text);
  }

  [Fact]
  public async Task SetDueAndClear_Selection_SendTheDayThenNull()
  {
    SearchViewModel search = await SelectedAsync(First);
    search.Bulk.OpenDuePopupCommand.Execute(null);
    Assert.False(search.Bulk.SetDueCommand.CanExecute(null));
    search.Bulk.DueDay = new DateTime(2027, 1, 15);
    Answer(BundlePropertiesChange.ForDueDate(new DateOnly(2027, 1, 15)), new BulkPropertiesResult(First, BulkOutcome.Changed, BundlePropertiesChange.ForDueDate(null), null));

    await search.Bulk.SetDueCommand.ExecuteAsync(null);
    Assert.Equal("Set the due date of 1 document to 15 Jan 2027", search.Bulk.ResultText);
    Assert.Equal("15 Jan 2027", Row(search, First).DueText);

    search.Bulk.OpenDuePopupCommand.Execute(null);
    Answer(BundlePropertiesChange.ForDueDate(null), new BulkPropertiesResult(First, BulkOutcome.Changed, BundlePropertiesChange.ForDueDate(new DateOnly(2027, 1, 15)), null));
    await search.Bulk.ClearDueCommand.ExecuteAsync(null);

    Assert.Equal(string.Empty, Row(search, First).DueText);
  }

  private void Answer(BundlePropertiesChange change, params BulkPropertiesResult[] results) =>
    _api.Setup(c => c.ChangePropertiesAsync(It.IsAny<IReadOnlyList<Guid>>(), change, It.IsAny<CancellationToken>())).ReturnsAsync(new BulkPropertiesAnswer(results, 0));

  private static SearchResultItem Row(SearchViewModel search, Guid bundleId) => search.Results.Single(r => r.BundleId == bundleId);

  // Three results: a received invoice, a contract and a letter.
  private async Task<SearchViewModel> SelectedAsync(params Guid[] selected)
  {
    _api.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([], "t1"));
    _api.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([Invoice, Contract, Letter], "d1"));
    _api.Setup(c => c.GetStatusesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<StatusSummary>([Received, Approved, Signed], "s1"));
    List<SearchHit> hits =
    [
      new(First, First, 1, 1, Title: "Document 1", DocumentType: new HitDocumentType(Invoice.Id, Invoice.Name), Status: new HitStatus(Received.Id, Received.Name, Received.Category)),
      new(Second, Second, 1, 2, Title: "Document 2", DocumentType: new HitDocumentType(Contract.Id, Contract.Name)),
      new(Third, Third, 1, 3, Title: "Document 3", DocumentType: new HitDocumentType(Letter.Id, Letter.Name)),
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