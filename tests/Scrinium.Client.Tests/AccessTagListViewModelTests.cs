using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 2: Settings → Access tags (AccessTagListViewModel).
public sealed class AccessTagListViewModelTests
{
  private static readonly DateTimeOffset Created = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
  private static readonly GroupRef Clerks = new(Guid.NewGuid(), "AP Clerks");
  private static readonly GroupRef Managers = new(Guid.NewGuid(), "AP Managers");
  private static readonly AdminAccessTag Invoice = new(
    Guid.NewGuid(), "AP Invoice", "teal", "Invoices to pay", false,
    [new AccessTagGrant(Clerks.Id, Clerks.Name, "write", true)], [Clerks], [], 500, 20, Created, "admin");
  private static readonly AdminAccessTag Unused = new(
    Guid.NewGuid(), "Board", "blue", null, false,
    [new AccessTagGrant(Managers.Id, Managers.Name, "read", false)], [], [Managers], 0, 0, Created, null);
  private static readonly AdminAccessTag Old = new(
    Guid.NewGuid(), "Old route", "red", null, true,
    [new AccessTagGrant(Managers.Id, Managers.Name, "read", false)], [], [], 3, 0, Created, "jane");

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly FakeTimeProvider _time = new(Created);

  public AccessTagListViewModelTests()
  {
    _api.Setup(a => a.GetAdminAccessTagsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Unused, Invoice, Old]);
    _api.Setup(a => a.GetRoutingMapAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new RoutingMap(
      [Clerks, Managers],
      [new TagSummary(Invoice.Id, Invoice.Name, Invoice.Color, null, false), new TagSummary(Unused.Id, Unused.Name, Unused.Color, null, false)],
      [new RoutingMapCell(Clerks.Id, Invoice.Id, true, false, "write", true), new RoutingMapCell(Managers.Id, Unused.Id, false, true, "read", false)]));
    _api.Setup(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([], null));
    _api.Setup(a => a.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([], null));
  }

  [Fact]
  public async Task IsShown_Shown_LoadsActiveTagsByNameWithGrantsAndDelegation()
  {
    AccessTagListViewModel page = Page();

    page.IsShown = true;
    await page.PendingLoad;

    Assert.Equal(["AP Invoice", "Board"], page.Rows.Select(r => r.Name));
    AccessTagRow invoice = page.Rows[0];
    Assert.Equal("AP Clerks · Write · keeps Read", invoice.GrantsText);
    Assert.Equal(("AP Clerks", AccessTagRow.OnlyManageText), (invoice.AddedByText, invoice.RemovedByText));
    Assert.Equal(("500 documents", "admin · 23 Dec 2026"), (invoice.DocumentsText, invoice.CreatedText));
    Assert.Equal((true, "Updating 20"), (invoice.IsUpdating, invoice.UpdatingText));
    Assert.False(page.Rows[1].IsUpdating);
  }

  [Fact]
  public void IsShown_NotShown_LoadsNothing()
  {
    AccessTagListViewModel page = Page();

    Assert.Empty(page.Rows);
    _api.Verify(a => a.GetAdminAccessTagsAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ShowArchived_On_AddsArchivedTagsMarked()
  {
    AccessTagListViewModel page = await LoadedAsync();

    page.ShowArchived = true;

    AccessTagRow old = Assert.Single(page.Rows, r => r.Name == "Old route");
    Assert.Equal("Edit Access tag Old route, 3 documents, archived", old.AccessibleName);
  }

  [Fact]
  public async Task LoadAsync_Fails_ShowsTheErrorAndNotTheEmptyText()
  {
    _api.Setup(a => a.GetAdminAccessTagsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API can't be reached."));
    AccessTagListViewModel page = Page();

    await page.LoadAsync();

    Assert.Equal(("The API can't be reached.", false), (page.Error, page.IsEmpty));
  }

  [Fact]
  public async Task ShowRoutingMap_Loaded_ShowsGroupsByTagsWithIconsText()
  {
    AccessTagListViewModel page = await LoadedAsync();

    page.ShowRoutingMapCommand.Execute(null);

    Assert.Equal((true, false), (page.IsRoutingMapShown, page.IsListShown));
    Assert.Equal(["AP Invoice", "Board"], page.MapColumns);
    Assert.Equal(["AP Clerks", "AP Managers"], page.MapRows.Select(r => r.GroupName));
    RoutingMapCellItem clerksInvoice = page.MapRows[0].Cells[0];
    Assert.Equal("AP Invoice: adds, gets Write, keeps Read", clerksInvoice.AccessibleName);
    Assert.True(page.MapRows[0].Cells[1].IsEmpty);
    Assert.Equal("Board: removes, gets Read", page.MapRows[1].Cells[1].AccessibleName);
  }

  [Fact]
  public async Task SaveAsync_NewTagWithoutGrant_AsksForAGrantAndCreatesNothing()
  {
    AccessTagListViewModel page = await LoadedAsync();
    page.NewEntryCommand.Execute(null);
    page.EditName = "Payroll";

    await page.SaveCommand.ExecuteAsync(null);

    Assert.Equal(AccessTagListViewModel.GrantRequiredMessage, page.EditorError);
    Assert.True(page.IsEditorOpen);
    _api.Verify(a => a.CreateAccessTagAsync(It.IsAny<AccessTagCreate>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SaveAsync_BlankName_AsksForAName()
  {
    AccessTagListViewModel page = await LoadedAsync();
    page.NewEntryCommand.Execute(null);

    await page.SaveCommand.ExecuteAsync(null);

    Assert.Equal(AccessTagListViewModel.NameRequiredMessage, page.EditorError);
  }

  [Fact]
  public async Task SaveAsync_NewTag_SearchesGroupsAndCreatesWithGrantsAndDelegation()
  {
    PrincipalSummary payroll = new(Guid.NewGuid(), BundleAccessEntry.GroupKind, "Payroll");
    _api.Setup(a => a.SearchGroupsAsync("pay", AccessTagListViewModel.SearchLimit, It.IsAny<CancellationToken>())).ReturnsAsync([payroll]);
    AccessTagCreate? sent = null;
    _api.Setup(a => a.CreateAccessTagAsync(It.IsAny<AccessTagCreate>(), It.IsAny<CancellationToken>()))
      .Callback<AccessTagCreate, CancellationToken>((t, _) => sent = t)
      .ReturnsAsync(Unused);
    AccessTagListViewModel page = await LoadedAsync();
    page.NewEntryCommand.Execute(null);
    page.EditName = "  Payroll run ";
    page.GroupSearchText = "pay";

    await page.SearchGroupsCommand.ExecuteAsync(null);
    page.AddGrantCommand.Execute(Assert.Single(page.GroupResults));
    page.EditGrants[0].Level = "Read";
    page.EditGrants[0].KeepReadAfterHandOff = true;
    page.AddAdderCommand.Execute(payroll);
    page.AddAdderCommand.Execute(payroll);
    await page.SaveCommand.ExecuteAsync(null);

    Assert.NotNull(sent);
    Assert.Equal("Payroll run", sent.Name);
    Assert.Equal([new AccessTagGrantChange(payroll.Id, "read", true)], sent.Grants);
    Assert.Equal([payroll.Id], sent.AddedBy);
    Assert.Empty(sent.RemovedBy);
    Assert.False(page.IsEditorOpen);
  }

  [Fact]
  public async Task AddGrant_AtTheMost_AddsNoMore()
  {
    AccessTagListViewModel page = await LoadedAsync();
    page.NewEntryCommand.Execute(null);

    for (int i = 0; i < AccessTagListViewModel.MaxGrants + 1; i++)
    {
      page.AddGrantCommand.Execute(new PrincipalSummary(Guid.NewGuid(), BundleAccessEntry.GroupKind, "Group " + i));
    }

    Assert.Equal(AccessTagListViewModel.MaxGrants, page.EditGrants.Count);
    Assert.False(page.CanAddGrant);
  }

  [Fact]
  public async Task SaveAsync_GrantChangeOnAUsedTag_AsksToConfirmWithTheImpact()
  {
    _api.Setup(a => a.GetAccessTagImpactAsync(Invoice.Id, It.IsAny<CancellationToken>())).ReturnsAsync(500);
    AccessTagListViewModel page = await LoadedAsync();
    page.EditCommand.Execute(page.Rows[0]);
    page.EditGrants[0].Level = "Read";

    await page.SaveCommand.ExecuteAsync(null);

    Assert.True(page.IsConfirmingImpact);
    Assert.Equal("Changing this affects 500 documents. They are brought in line in the background.", page.ImpactText);
    _api.Verify(a => a.ReplaceAccessTagGrantsAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<AccessTagGrantChange>>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ConfirmImpactAsync_Confirmed_ReplacesOnlyTheGrants()
  {
    _api.Setup(a => a.GetAccessTagImpactAsync(Invoice.Id, It.IsAny<CancellationToken>())).ReturnsAsync(500);
    _api.Setup(a => a.ReplaceAccessTagGrantsAsync(Invoice.Id, It.IsAny<IReadOnlyList<AccessTagGrantChange>>(), It.IsAny<CancellationToken>())).ReturnsAsync(Invoice);
    AccessTagListViewModel page = await LoadedAsync();
    page.EditCommand.Execute(page.Rows[0]);
    page.EditGrants[0].Level = "Read";
    await page.SaveCommand.ExecuteAsync(null);

    await page.ConfirmImpactCommand.ExecuteAsync(null);

    _api.Verify(a => a.ReplaceAccessTagGrantsAsync(Invoice.Id, It.Is<IReadOnlyList<AccessTagGrantChange>>(g => g.Single() == new AccessTagGrantChange(Clerks.Id, "read", true)), It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(a => a.ChangeAccessTagAsync(It.IsAny<Guid>(), It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>()), Times.Never);
    _api.Verify(a => a.ReplaceAccessTagDelegatesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.False(page.IsEditorOpen);
  }

  [Fact]
  public async Task CancelImpact_Cancelled_KeepsThePanelAndSavesNothing()
  {
    _api.Setup(a => a.GetAccessTagImpactAsync(Invoice.Id, It.IsAny<CancellationToken>())).ReturnsAsync(500);
    AccessTagListViewModel page = await LoadedAsync();
    page.EditCommand.Execute(page.Rows[0]);
    page.RemoveGrantCommand.Execute(page.EditGrants[0]);
    page.AddGrantCommand.Execute(new PrincipalSummary(Managers.Id, BundleAccessEntry.GroupKind, Managers.Name));
    await page.SaveCommand.ExecuteAsync(null);

    page.CancelImpactCommand.Execute(null);

    Assert.Equal((false, true), (page.IsConfirmingImpact, page.IsEditorOpen));
    _api.Verify(a => a.ReplaceAccessTagGrantsAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<AccessTagGrantChange>>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SaveAsync_DelegationChangeOnly_ReplacesTheDelegationWithoutAskingImpact()
  {
    _api.Setup(a => a.ReplaceAccessTagDelegatesAsync(Invoice.Id, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(Invoice);
    AccessTagListViewModel page = await LoadedAsync();
    page.EditCommand.Execute(page.Rows[0]);
    page.RemoveAdderCommand.Execute(page.EditAdders[0]);
    page.AddRemoverCommand.Execute(new PrincipalSummary(Managers.Id, BundleAccessEntry.GroupKind, Managers.Name));

    await page.SaveCommand.ExecuteAsync(null);

    _api.Verify(a => a.ReplaceAccessTagDelegatesAsync(Invoice.Id, It.Is<IReadOnlyList<Guid>>(g => g.Count == 0), It.Is<IReadOnlyList<Guid>>(g => g.Single() == Managers.Id), It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(a => a.GetAccessTagImpactAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.False(page.HasNoRemovers);
  }

  [Fact]
  public async Task SaveAsync_ServerRefuses_ShowsTheReasonAndKeepsThePanel()
  {
    _api.Setup(a => a.ChangeAccessTagAsync(Invoice.Id, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("That name is taken."));
    AccessTagListViewModel page = await LoadedAsync();
    page.EditCommand.Execute(page.Rows[0]);
    page.EditName = "Board";

    await page.SaveCommand.ExecuteAsync(null);

    Assert.Equal(("That name is taken.", true), (page.EditorError, page.IsEditorOpen));
  }

  [Fact]
  public async Task DeleteAsync_UnusedTag_DeletesAndClosesThePanel()
  {
    AccessTagListViewModel page = await LoadedAsync();
    page.EditCommand.Execute(page.Rows[1]);

    await page.DeleteCommand.ExecuteAsync(null);

    _api.Verify(a => a.DeleteAccessTagAsync(Unused.Id, It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(page.IsEditorOpen);
  }

  [Fact]
  public async Task CanDelete_UsedTag_IsFalseAndTheTooltipSaysArchive()
  {
    AccessTagListViewModel page = await LoadedAsync();

    page.EditCommand.Execute(page.Rows[0]);

    Assert.Equal((false, true, false), (page.CanDelete, page.CanArchive, page.CanRestore));
    Assert.Equal("Used by 500 documents; archive it instead", page.DeleteToolTip);
  }

  [Fact]
  public async Task ArchiveAsync_Tag_ArchivesAndReloads()
  {
    _api.Setup(a => a.ArchiveAccessTagAsync(Invoice.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Invoice with { Archived = true });
    AccessTagListViewModel page = await LoadedAsync();
    page.EditCommand.Execute(page.Rows[0]);

    await page.ArchiveCommand.ExecuteAsync(null);

    _api.Verify(a => a.ArchiveAccessTagAsync(Invoice.Id, It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(a => a.GetAdminAccessTagsAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    Assert.True(page.CanRestore);
  }

  [Fact]
  public async Task Clear_Loaded_ForgetsEverything()
  {
    AccessTagListViewModel page = await LoadedAsync();
    page.ShowRoutingMapCommand.Execute(null);

    page.Clear();

    Assert.Empty(page.Rows);
    Assert.Empty(page.MapRows);
    Assert.Equal((false, false), (page.IsShown, page.IsRoutingMapShown));
  }

  private AccessTagListViewModel Page() => new(_api.Object, new MetadataLists(_api.Object, _time), _time);

  private async Task<AccessTagListViewModel> LoadedAsync()
  {
    AccessTagListViewModel page = Page();
    await page.LoadAsync();
    return page;
  }
}