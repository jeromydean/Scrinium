using System.Net;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Metadata;

// POC-5 slice 6: Settings → Tags and Document types (TagListViewModel, DocumentTypeListViewModel).
public sealed class MetadataListPageViewModelTests
{
  private static readonly DateTimeOffset Created = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
  private static readonly AdminListEntry Finance = new(Guid.NewGuid(), "Finance", "teal", "Money", false, 12, Created, "admin");
  private static readonly AdminListEntry Unused = new(Guid.NewGuid(), "Archive me", "blue", null, false, 0, Created, null);
  private static readonly AdminListEntry Old = new(Guid.NewGuid(), "Old", "red", null, true, 3, Created, "jane");

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly FakeTimeProvider _time = new(Created);

  public MetadataListPageViewModelTests()
  {
    _api.Setup(a => a.GetAdminListAsync(MetadataListKind.Tags, It.IsAny<CancellationToken>())).ReturnsAsync([Unused, Finance, Old]);
    _api.Setup(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([], null));
    _api.Setup(a => a.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([], null));
  }

  [Fact]
  public async Task IsShown_Shown_LoadsActiveEntriesByName()
  {
    TagListViewModel page = Tags();

    page.IsShown = true;
    await page.PendingLoad;

    Assert.Equal(["Archive me", "Finance"], page.Rows.Select(r => r.Name));
    MetadataListRow finance = page.Rows[1];
    Assert.Equal(("12 documents", "admin · 23 Dec 2026", "teal"), (finance.DocumentsText, finance.CreatedText, finance.Swatch?.Name));
    Assert.Equal("0 documents", page.Rows[0].DocumentsText);
    Assert.Equal("23 Dec 2026", page.Rows[0].CreatedText);
  }

  [Fact]
  public void IsShown_NotShown_LoadsNothing()
  {
    TagListViewModel page = Tags();

    Assert.Empty(page.Rows);
    _api.Verify(a => a.GetAdminListAsync(It.IsAny<MetadataListKind>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ShowArchived_On_AddsArchivedEntriesMarked()
  {
    TagListViewModel page = await LoadedTagsAsync();

    page.ShowArchived = true;

    MetadataListRow old = Assert.Single(page.Rows, r => r.Name == "Old");
    Assert.True(old.IsArchived);
    Assert.Equal("Edit Old, 3 documents, archived", old.AccessibleName);
  }

  [Fact]
  public async Task LoadAsync_Fails_ShowsTheErrorAndNotTheEmptyText()
  {
    _api.Setup(a => a.GetAdminListAsync(MetadataListKind.Tags, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API can't be reached."));
    TagListViewModel page = Tags();

    await page.LoadAsync();

    Assert.Equal("The API can't be reached.", page.Error);
    Assert.False(page.IsEmpty);
  }

  [Fact]
  public async Task LoadAsync_NoEntries_ShowsTheEmptyText()
  {
    _api.Setup(a => a.GetAdminListAsync(MetadataListKind.DocumentTypes, It.IsAny<CancellationToken>())).ReturnsAsync([]);
    DocumentTypeListViewModel page = Types();

    await page.LoadAsync();

    Assert.True(page.IsEmpty);
    Assert.Equal("No document types yet. Choose New document type to add one.", page.EmptyText);
  }

  [Fact]
  public async Task NewEntry_Opened_ChoosesTheLeastUsedColour()
  {
    TagListViewModel page = await LoadedTagsAsync();

    page.NewEntryCommand.Execute(null);

    // teal and blue are used by active tags (the archived red doesn't count): indigo is the first unused.
    Assert.Equal(("New tag", false, "indigo"), (page.EditorTitle, page.IsEditingExisting, page.EditColor.Name));
    Assert.True(page.IsEditorOpen);
  }

  [Fact]
  public async Task Save_NewTag_CreatesItClosesThePanelAndReloadsBothLists()
  {
    AdminListEntry created = new(Guid.NewGuid(), "Legal", "purple", "Contracts", false, 0, Created, "admin");
    _api.Setup(a => a.CreateAdminListEntryAsync(MetadataListKind.Tags, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>())).ReturnsAsync(created);
    TagListViewModel page = await LoadedTagsAsync();
    page.NewEntryCommand.Execute(null);
    page.EditName = "  Legal ";
    page.EditDescription = "Contracts";
    page.ChooseColorCommand.Execute(TagPalette.Find("purple"));

    await page.SaveCommand.ExecuteAsync(null);

    _api.Verify(a => a.CreateAdminListEntryAsync(MetadataListKind.Tags, new ListEntryChange("Legal", "purple", "Contracts"), It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(a => a.GetAdminListAsync(MetadataListKind.Tags, It.IsAny<CancellationToken>()), Times.Exactly(2));
    _api.Verify(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(page.IsEditorOpen);
  }

  [Fact]
  public async Task Save_BlankName_AsksForANameAndSendsNothing()
  {
    TagListViewModel page = await LoadedTagsAsync();
    page.NewEntryCommand.Execute(null);
    page.EditName = "   ";

    await page.SaveCommand.ExecuteAsync(null);

    Assert.Equal(MetadataListPageViewModel.NameRequiredMessage, page.EditorError);
    Assert.True(page.IsEditorOpen);
    _api.Verify(a => a.CreateAdminListEntryAsync(It.IsAny<MetadataListKind>(), It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task Save_DuplicateName_KeepsThePanelOpenWithTheServersReason()
  {
    _api.Setup(a => a.CreateAdminListEntryAsync(MetadataListKind.Tags, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("Another entry already has this name (archived ones count too).", HttpStatusCode.Conflict));
    TagListViewModel page = await LoadedTagsAsync();
    page.NewEntryCommand.Execute(null);
    page.EditName = "finance";

    await page.SaveCommand.ExecuteAsync(null);

    Assert.Equal("Another entry already has this name (archived ones count too).", page.EditorError);
    Assert.True(page.IsEditorOpen);
    Assert.Equal("finance", page.EditName);
  }

  [Fact]
  public async Task Save_RenamedTag_ChangesItsNameColourAndDescription()
  {
    _api.Setup(a => a.ChangeAdminListEntryAsync(MetadataListKind.Tags, Finance.Id, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Finance with { Name = "Accounts" });
    TagListViewModel page = await LoadedTagsAsync();
    page.EditCommand.Execute(page.Rows.Single(r => r.Name == "Finance"));
    Assert.Equal(("Edit tag", "Finance", "Money", "teal"), (page.EditorTitle, page.EditName, page.EditDescription, page.EditColor.Name));
    page.EditName = "Accounts";
    page.EditDescription = string.Empty;

    await page.SaveCommand.ExecuteAsync(null);

    _api.Verify(a => a.ChangeAdminListEntryAsync(MetadataListKind.Tags, Finance.Id, new ListEntryChange("Accounts", "teal", ""), It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(page.IsEditorOpen);
  }

  [Fact]
  public async Task Archive_ActiveTag_ArchivesAndOffersRestore()
  {
    _api.Setup(a => a.ArchiveAdminListEntryAsync(MetadataListKind.Tags, Finance.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Finance with { Archived = true });
    TagListViewModel page = await LoadedTagsAsync();
    page.EditCommand.Execute(page.Rows.Single(r => r.Name == "Finance"));
    Assert.Equal((true, false), (page.CanArchive, page.CanRestore));

    await page.ArchiveCommand.ExecuteAsync(null);

    _api.Verify(a => a.ArchiveAdminListEntryAsync(MetadataListKind.Tags, Finance.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.True(page.IsEditorOpen);
    Assert.Equal((false, true), (page.CanArchive, page.CanRestore));
  }

  [Fact]
  public async Task Restore_ArchivedTag_RestoresIt()
  {
    _api.Setup(a => a.RestoreAdminListEntryAsync(MetadataListKind.Tags, Old.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Old with { Archived = false });
    TagListViewModel page = await LoadedTagsAsync();
    page.ShowArchived = true;
    page.EditCommand.Execute(page.Rows.Single(r => r.Name == "Old"));

    await page.RestoreCommand.ExecuteAsync(null);

    _api.Verify(a => a.RestoreAdminListEntryAsync(MetadataListKind.Tags, Old.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal((true, false), (page.CanArchive, page.CanRestore));
  }

  [Fact]
  public async Task Delete_UsedTag_IsDisabledAndSaysWhy()
  {
    TagListViewModel page = await LoadedTagsAsync();
    page.EditCommand.Execute(page.Rows.Single(r => r.Name == "Finance"));

    await page.DeleteCommand.ExecuteAsync(null);

    Assert.False(page.CanDelete);
    Assert.Equal("Used by 12 documents; archive it instead", page.DeleteToolTip);
    _api.Verify(a => a.DeleteAdminListEntryAsync(It.IsAny<MetadataListKind>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task Delete_UnusedTag_DeletesItAndClosesThePanel()
  {
    TagListViewModel page = await LoadedTagsAsync();
    page.EditCommand.Execute(page.Rows.Single(r => r.Name == "Archive me"));
    Assert.True(page.CanDelete);

    await page.DeleteCommand.ExecuteAsync(null);

    _api.Verify(a => a.DeleteAdminListEntryAsync(MetadataListKind.Tags, Unused.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(page.IsEditorOpen);
  }

  [Fact]
  public async Task Delete_RefusedByTheServer_ShowsItsReason()
  {
    _api.Setup(a => a.DeleteAdminListEntryAsync(MetadataListKind.Tags, Unused.Id, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("Used by 1 document; archive it instead.", HttpStatusCode.Conflict));
    TagListViewModel page = await LoadedTagsAsync();
    page.EditCommand.Execute(page.Rows.Single(r => r.Name == "Archive me"));

    await page.DeleteCommand.ExecuteAsync(null);

    Assert.Equal("Used by 1 document; archive it instead.", page.EditorError);
    Assert.True(page.IsEditorOpen);
  }

  [Fact]
  public async Task Save_NewDocumentType_SendsNoColour()
  {
    _api.Setup(a => a.GetAdminListAsync(MetadataListKind.DocumentTypes, It.IsAny<CancellationToken>())).ReturnsAsync([]);
    _api.Setup(a => a.CreateAdminListEntryAsync(MetadataListKind.DocumentTypes, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new AdminListEntry(Guid.NewGuid(), "Contract", null, null, false, 0, Created, "admin"));
    DocumentTypeListViewModel page = Types();
    await page.LoadAsync();
    page.NewEntryCommand.Execute(null);
    page.EditName = "Contract";

    await page.SaveCommand.ExecuteAsync(null);

    Assert.False(page.HasColor);
    Assert.Equal("New document type", page.NewEntryText);
    _api.Verify(a => a.CreateAdminListEntryAsync(MetadataListKind.DocumentTypes, It.Is<ListEntryChange>(e => e.Name == "Contract" && e.Color == null && e.Description == "" && e.Category == null && e.StatusIds!.Count == 0), It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(a => a.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Clear_SignedOut_ForgetsTheListAndClosesThePanel()
  {
    TagListViewModel page = await LoadedTagsAsync();
    page.EditCommand.Execute(page.Rows[0]);

    page.Clear();

    Assert.Empty(page.Rows);
    Assert.Equal((false, false), (page.IsEditorOpen, page.IsShown));
  }

  private TagListViewModel Tags() => new(_api.Object, new MetadataLists(_api.Object, _time), _time);

  private DocumentTypeListViewModel Types() => new(_api.Object, new MetadataLists(_api.Object, _time), _time);

  private async Task<TagListViewModel> LoadedTagsAsync()
  {
    TagListViewModel page = Tags();
    await page.LoadAsync();
    return page;
  }
}