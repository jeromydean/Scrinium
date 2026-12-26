using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// WORK-1: the status, the assignee and the dates in Details.
public sealed class DocumentPropertiesWorkTests
{
  private static readonly Guid BundleId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly DateTimeOffset At = new(2026, 12, 23, 14, 5, 0, TimeSpan.Zero);
  private static readonly StatusSummary Received = new(Guid.NewGuid(), "Received", null, StatusCategories.New, false);
  private static readonly StatusSummary Approved = new(Guid.NewGuid(), "Approved", null, StatusCategories.Done, false);
  private static readonly DocumentTypeSummary InvoiceType = new(Guid.NewGuid(), "Invoice", null, false, [Received.Id, Approved.Id]);
  private static readonly DocumentTypeSummary LetterType = new(Guid.NewGuid(), "Letter", null, false);
  private static readonly BundleDocumentType Invoice = new(InvoiceType.Id, "Invoice", false);
  private static readonly BundleDocumentType Letter = new(LetterType.Id, "Letter", false);
  private static readonly BundleAssignee Dana = new(Guid.NewGuid(), BundleAccessEntry.UserKind, "Dana Smith", MayOpen: true);
  private static readonly BundleAssignee Me = new(Guid.NewGuid(), BundleAccessEntry.UserKind, "Alex Morgan", IsMe: true, MayOpen: true);

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly FakeTimeProvider _time = new(At);

  public DocumentPropertiesWorkTests()
  {
    _api.Setup(a => a.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([InvoiceType, LetterType], "1"));
    _api.Setup(a => a.GetStatusesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<StatusSummary>([Received, Approved], "1"));
    _api.Setup(a => a.SearchAssigneesAsync(BundleId, It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([Me, Dana]);
  }

  [Fact]
  public void Load_NothingSetAndTypeWithoutStatuses_HidesTheRowsBehindAdd()
  {
    DocumentPropertiesViewModel properties = Create(Details(Letter));

    Assert.False(properties.IsStatusRowShown);
    Assert.False(properties.IsAssigneeRowShown);
    Assert.All(properties.Days, d => Assert.False(d.IsShown));
    Assert.True(properties.CanAddRow);
  }

  [Fact]
  public void Load_TypeWithStatuses_ShowsEmptyStatusAndAssigneeRows()
  {
    DocumentPropertiesViewModel properties = Create(Details(Invoice));

    Assert.True(properties.IsStatusRowShown);
    Assert.Equal("No status", properties.StatusText);
    Assert.True(properties.IsAssigneeRowShown);
    Assert.Equal("Nobody", properties.AssigneeText);
    Assert.All(properties.Days, d => Assert.False(d.IsShown));
  }

  [Fact]
  public void Load_Values_ShowsThemWithSinceAndLinks()
  {
    DocumentPropertiesViewModel properties = Create(Details(Invoice) with
    {
      Status = new BundleStatus(Approved.Id, "Approved", StatusCategories.Done, Since: At.AddDays(-11)),
      AssignedTo = Me,
      DueDate = new DateOnly(2026, 12, 31),
    });

    Assert.Equal(("Approved", StatusCategories.Done, "since 12 Dec"), (properties.StatusText, properties.StatusCategory, properties.StatusSinceText));
    Assert.Equal(Approved.Id.ToString(), properties.StatusLink?.Value);
    Assert.Equal("You", properties.AssigneeText);
    Assert.True(properties.AssigneeLink?.IsMe);
    DocumentDayItem due = Assert.Single(properties.Days, d => d.IsShown);
    Assert.Equal(("Due date", new DateTime(2026, 12, 31)), (due.Label, due.Value));
  }

  [Fact]
  public void Load_ReadOnly_ShowsOnlySetValuesAndNoAdd()
  {
    DocumentPropertiesViewModel properties = Create(Details(Invoice, canEdit: false));

    Assert.False(properties.IsStatusRowShown);
    Assert.False(properties.IsAssigneeRowShown);
    Assert.False(properties.CanAddRow);
    Assert.Equal(DocumentPropertiesViewModel.ReadOnlyReason, properties.StatusPickerTooltip);
  }

  [Fact]
  public async Task OpenStatusPicker_Type_ListsItsStatusesInOrder()
  {
    DocumentPropertiesViewModel properties = Create(Details(Invoice, status: Received));

    await properties.OpenStatusPickerCommand.ExecuteAsync(null);

    Assert.True(properties.IsStatusPickerOpen);
    Assert.Equal(["Received", "Approved", "No status"], properties.StatusChoices.Select(c => c.Name));
    Assert.True(properties.StatusChoices.Single(c => c.Name == "Received").IsCurrent);
  }

  [Theory]
  [InlineData(false, DocumentPropertiesViewModel.NoTypeForStatusReason)]
  [InlineData(true, DocumentPropertiesViewModel.NoStatusesReason)]
  public async Task OpenStatusPicker_NothingToPick_SaysWhy(bool hasType, string expected)
  {
    DocumentPropertiesViewModel properties = Create(Details(hasType ? Letter : null));

    await properties.OpenStatusPickerCommand.ExecuteAsync(null);

    Assert.False(properties.IsStatusPickerOpen);
    Assert.Equal(expected, properties.ErrorText);
  }

  [Fact]
  public async Task CommitStatus_FilterText_SavesTheMatchAndUndoPutsTheOldOneBack()
  {
    DocumentPropertiesViewModel properties = Create(Details(Invoice, status: Received));
    await properties.OpenStatusPickerCommand.ExecuteAsync(null);
    AnswerSave(Props(2, Invoice) with { Status = Status(Approved) });

    properties.StatusFilterText = "app";
    await properties.CommitStatusCommand.ExecuteAsync(null);

    VerifySaved(BundlePropertiesChange.ForStatus(Approved.Id));
    Assert.Equal("Approved", properties.StatusText);
    Assert.True(properties.IsStatusSaved);
    Assert.False(properties.IsStatusPickerOpen);

    AnswerSave(Props(3, Invoice) with { Status = Status(Received) });
    await properties.UndoCommand.ExecuteAsync(null);
    VerifySaved(BundlePropertiesChange.ForStatus(Received.Id));
    Assert.Equal("Received", properties.StatusText);
  }

  [Fact]
  public async Task UndoType_StatusBefore_BringsTheStatusBackWithTheType()
  {
    DocumentPropertiesViewModel properties = Create(Details(Invoice, status: Approved));
    await properties.OpenTypePickerCommand.ExecuteAsync(null);
    AnswerSave(Props(2, Letter));
    await properties.SetDocumentTypeCommand.ExecuteAsync(properties.TypeChoices.Single(c => c.Label == "Letter"));
    Assert.Equal("No status", properties.StatusText);
    AnswerSave(Props(3, Invoice) with { Status = Status(Approved) });

    await properties.UndoCommand.ExecuteAsync(null);

    VerifySaved(BundlePropertiesChange.ForTypeAndStatus(Invoice.Id, Approved.Id));
    Assert.Equal("Approved", properties.StatusText);
  }

  [Fact]
  public async Task OpenAssigneePicker_FromAdd_ShowsTheRowAndAssignToMeFirst()
  {
    DocumentPropertiesViewModel properties = Create(Details(Letter));

    await properties.OpenAssigneePickerCommand.ExecuteAsync(null);
    await properties.AssigneePicker.PendingSearch;

    Assert.True(properties.IsAssigneeRowShown);
    Assert.True(properties.IsAssigneePickerOpen);
    Assert.Equal(["Assign to me", "Dana Smith"], properties.AssigneePicker.Choices.Select(c => c.Label));
  }

  [Fact]
  public async Task Assign_SomebodyWithoutAccess_WarnsAndGiveAccessShares()
  {
    DocumentPropertiesViewModel properties = Create(Details(Invoice) with { CanManageAccess = true });
    await properties.OpenAssigneePickerCommand.ExecuteAsync(null);
    await properties.AssigneePicker.PendingSearch;
    AnswerSave(Props(2, Invoice) with { AssignedTo = Dana with { MayOpen = false } });

    await properties.AssigneePicker.ChooseCommand.ExecuteAsync(properties.AssigneePicker.Choices.Single(c => c.Name == "Dana Smith"));

    VerifySaved(BundlePropertiesChange.ForAssignee(Dana.Id));
    Assert.Equal("Dana Smith may not be able to open this document.", properties.AssigneeWarning);
    Assert.True(properties.CanGiveAccess);
    Assert.False(properties.MustAskForAccess);
    bool shared = false;
    properties.AccessChanged += (_, _) => shared = true;

    await properties.GiveAccessCommand.ExecuteAsync(null);

    _api.Verify(
      a => a.UpdateBundleAccessAsync(BundleId, It.Is<IReadOnlyList<AccessChange>>(c => c.SequenceEqual(new[] { new AccessChange(Dana.Id, AccessLevels.Write) })), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()),
      Times.Once);
    Assert.True(shared);
  }

  [Fact]
  public void Load_AssigneeWithoutAccessAndNoManage_SaysWhoToAsk()
  {
    DocumentPropertiesViewModel properties = Create(Details(Invoice) with { AssignedTo = Dana with { MayOpen = false } });

    Assert.True(properties.HasAssigneeWarning);
    Assert.False(properties.CanGiveAccess);
    Assert.True(properties.MustAskForAccess);
  }

  [Fact]
  public async Task DayValue_AddedThenPickedThenCleared_SavesEachAtOnce()
  {
    DocumentPropertiesViewModel properties = Create(Details(Letter));
    DocumentDayItem due = properties.Days.Single(d => d.Field == PropertyField.DueDate);
    properties.AddDayCommand.Execute(due);
    Assert.True(due.IsShown);
    AnswerSave(Props(2, Letter) with { DueDate = new DateOnly(2027, 1, 15) });

    due.Value = new DateTime(2027, 1, 15);
    await due.PendingSave;

    VerifySaved(BundlePropertiesChange.ForDueDate(new DateOnly(2027, 1, 15)));
    Assert.True(due.IsSaved);

    AnswerSave(Props(3, Letter));
    due.ClearCommand.Execute(null);
    await due.PendingSave;
    VerifySaved(BundlePropertiesChange.ForDueDate(null));
  }

  private DocumentPropertiesViewModel Create(BundleDetails details)
  {
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(details);
    DocumentPropertiesViewModel properties = new(_api.Object, BundleId, _time, TimeZoneInfo.Utc);
    properties.Load(details);
    return properties;
  }

  private void AnswerSave(BundleProperties saved) =>
    _api.Setup(a => a.UpdateBundlePropertiesAsync(BundleId, It.IsAny<long>(), It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(saved, IsConflict: false));

  private void VerifySaved(BundlePropertiesChange change) =>
    _api.Verify(a => a.UpdateBundlePropertiesAsync(BundleId, It.IsAny<long>(), change, It.IsAny<CancellationToken>()), Times.Once);

  private static BundleStatus Status(StatusSummary status) => new(status.Id, status.Name, status.Category, Since: At);

  private static BundleProperties Props(long version, BundleDocumentType? type) => new(version, null, type, At, "You");

  private static BundleDetails Details(BundleDocumentType? type, bool canEdit = true, StatusSummary? status = null) =>
    new(
      BundleId,
      10423,
      null,
      "Document 10423",
      At,
      BundleDetails.CreatedByYou,
      2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 100, 2)],
      new PageTextCounts(2, 0, 0),
      new AccessSummary(1, 0, 0, 0),
      DocumentType: type,
      CanEdit: canEdit,
      Status: status is null ? null : Status(status));
}