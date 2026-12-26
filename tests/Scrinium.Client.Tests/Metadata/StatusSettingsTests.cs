using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Metadata;

// WORK-1: Settings → Statuses, and the statuses of a type in Settings → Document types.
public sealed class StatusSettingsTests
{
  private static readonly DateTimeOffset Created = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
  private static readonly StatusSummary Received = new(Guid.NewGuid(), "Received", null, StatusCategories.New, false);
  private static readonly StatusSummary Approved = new(Guid.NewGuid(), "Approved", null, StatusCategories.Done, false);
  private static readonly StatusSummary Parked = new(Guid.NewGuid(), "Parked", null, StatusCategories.InProgress, true);
  private static readonly AdminListEntry ApprovedEntry = new(Approved.Id, "Approved", null, null, false, 12, Created, "admin", StatusCategories.Done, DocumentTypes: 2);
  private static readonly AdminListEntry ReceivedEntry = new(Received.Id, "Received", null, null, false, 0, Created, "admin", StatusCategories.New, DocumentTypes: 1);
  private static readonly AdminListEntry UnusedEntry = new(Guid.NewGuid(), "Checking", null, null, false, 0, Created, "admin", StatusCategories.InProgress);

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly FakeTimeProvider _time = new(Created);
  private readonly MetadataLists _lists;

  public StatusSettingsTests()
  {
    _api.Setup(a => a.GetAdminListAsync(MetadataListKind.Statuses, It.IsAny<CancellationToken>())).ReturnsAsync([ApprovedEntry, UnusedEntry, ReceivedEntry]);
    _api.Setup(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([], "1"));
    _api.Setup(a => a.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([], "1"));
    _api.Setup(a => a.GetStatusesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<StatusSummary>([Received, Approved, Parked], "1"));
    _lists = new MetadataLists(_api.Object, _time);
  }

  [Fact]
  public async Task Rows_Statuses_AreByCategoryWithWhatUsesThem()
  {
    StatusListViewModel page = await StatusesAsync();

    Assert.Equal(["Received", "Checking", "Approved"], page.Rows.Select(r => r.Name));
    Assert.Equal(["New", "In progress", "Done"], page.Rows.Select(r => r.CategoryText));
    Assert.Equal(["1 document type", "0 documents", "12 documents and 2 document types"], page.Rows.Select(r => r.UsedByText));
  }

  [Fact]
  public async Task Edit_UsedOnlyByAType_CannotBeDeletedAndSaysWhy()
  {
    StatusListViewModel page = await StatusesAsync();

    page.EditCommand.Execute(page.Rows[0]);
    Assert.False(page.CanDelete);
    Assert.Equal("Used by 1 document type; archive it instead", page.DeleteToolTip);

    page.EditCommand.Execute(page.Rows[1]);
    Assert.True(page.CanDelete);
  }

  [Fact]
  public async Task Save_NewStatus_SendsItsCategory()
  {
    StatusListViewModel page = await StatusesAsync();
    _api.Setup(a => a.CreateAdminListEntryAsync(MetadataListKind.Statuses, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>())).ReturnsAsync(UnusedEntry);
    page.NewEntryCommand.Execute(null);
    Assert.Equal(StatusCategories.New, page.EditCategory.Category);
    page.EditName = "Paid";
    page.EditCategory = page.Categories.Single(c => c.Name == "Done");

    await page.SaveCommand.ExecuteAsync(null);

    Assert.Equal("New status", page.NewEntryText);
    _api.Verify(a => a.CreateAdminListEntryAsync(MetadataListKind.Statuses, new ListEntryChange("Paid", null, "", StatusCategories.Done, null), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task EditStatuses_AddMoveRemove_SavesTheOrder()
  {
    Guid typeId = Guid.NewGuid();
    AdminListEntry invoice = new(typeId, "Invoice", null, null, false, 3, Created, "admin", StatusIds: [Received.Id, Parked.Id]);
    _api.Setup(a => a.GetAdminListAsync(MetadataListKind.DocumentTypes, It.IsAny<CancellationToken>())).ReturnsAsync([invoice]);
    _api.Setup(a => a.ChangeAdminListEntryAsync(MetadataListKind.DocumentTypes, typeId, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>())).ReturnsAsync(invoice);
    await _lists.RefreshAsync(TestContext.Current.CancellationToken);
    DocumentTypeListViewModel page = new(_api.Object, _lists, _time);
    await page.LoadAsync();
    page.EditCommand.Execute(page.Rows[0]);
    Assert.Equal(["Received", "Parked (archived)"], page.EditStatuses.Select(s => s.Label));
    Assert.Equal("New · starting status", page.EditStatuses[0].Detail);
    Assert.Equal(["Approved"], page.AddableStatuses.Select(s => s.Name));

    page.AddStatusCommand.Execute(page.AddableStatuses[0]);
    Assert.False(page.CanAddStatus);
    page.MoveStatusUpCommand.Execute(page.EditStatuses[2]);
    page.RemoveStatusCommand.Execute(page.EditStatuses[2]);
    page.MoveStatusDownCommand.Execute(page.EditStatuses[0]);
    await page.SaveCommand.ExecuteAsync(null);

    _api.Verify(
      a => a.ChangeAdminListEntryAsync(MetadataListKind.DocumentTypes, typeId, It.Is<ListEntryChange>(c => c.StatusIds!.SequenceEqual(new[] { Approved.Id, Received.Id })), It.IsAny<CancellationToken>()),
      Times.Once);
  }

  [Fact]
  public async Task NewEntry_NoStatusesAtAll_SaysWhereToAddThem()
  {
    _api.Setup(a => a.GetStatusesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<StatusSummary>([], "2"));
    await _lists.RefreshAsync(TestContext.Current.CancellationToken);
    DocumentTypeListViewModel page = new(_api.Object, _lists, _time);

    page.NewEntryCommand.Execute(null);

    Assert.Equal(DocumentTypeListViewModel.NoStatusesText, page.StatusesNote);
    Assert.False(page.CanAddStatus);
  }

  [Theory]
  [InlineData(StatusCategories.New, "slate")]
  [InlineData(StatusCategories.InProgress, "blue")]
  [InlineData(StatusCategories.Done, "green")]
  [InlineData(StatusCategories.Canceled, "red")]
  [InlineData(null, "slate")]
  public void For_Category_HasItsColour(string? category, string expected)
  {
    Assert.Equal(expected, StatusColors.For(category).Name);
  }

  private async Task<StatusListViewModel> StatusesAsync()
  {
    StatusListViewModel page = new(_api.Object, _lists, _time);
    await page.LoadAsync();
    return page;
  }
}