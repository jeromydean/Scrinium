using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class AccessListViewModelTests
{
  private static readonly Guid BundleId = Guid.Parse("55555555-5555-5555-5555-555555555555");
  private static readonly Guid Owner = Guid.Parse("a11ce000-0000-4000-8000-000000000001");
  private static readonly Guid Staff = Guid.Parse("57aff000-0000-4000-8000-000000000004");
  private static readonly Guid Colleague = Guid.Parse("b0b00000-0000-4000-8000-000000000002");

  private static readonly BundleAccessEntry OwnerManage = new(Owner, BundleAccessEntry.UserKind, "Ada", AccessLevels.Manage, BundleAccessEntry.UploadDefaultSource, DateTimeOffset.UnixEpoch);
  private static readonly BundleAccessEntry StaffRead = new(Staff, BundleAccessEntry.GroupKind, "Staff", AccessLevels.Read, BundleAccessEntry.UploadDefaultSource, DateTimeOffset.UnixEpoch);
  private static readonly BundleAccessEntry ColleagueWrite = new(Colleague, BundleAccessEntry.UserKind, "Bo", AccessLevels.Write, BundleAccessEntry.PersonSource, DateTimeOffset.UnixEpoch);

  private readonly Mock<IScriniumApiClient> _api = new();
  private List<AccessChange>? _sentEntries;
  private List<Guid>? _sentRemove;

  [Fact]
  public async Task LoadAsync_Entries_ShowsEachWithKindLevelAndSource()
  {
    AnswerAccess(OwnerManage, StaffRead, ColleagueWrite);
    AccessListViewModel list = Create();

    await list.LoadAsync();

    Assert.True(list.IsLoaded);
    Assert.Equal(
      [("Ada", "Person", 3, "Upload default"), ("Staff", "Group", 0, "Upload default"), ("Bo", "Person", 1, "")],
      list.Entries.Select(e => (e.DisplayName, e.KindText, e.LevelIndex, e.SourceText)));
  }

  [Fact]
  public async Task LoadAsync_EntriesOfEachKind_CountsThemInTheSummary()
  {
    BundleAccessEntry role = new(Guid.NewGuid(), BundleAccessEntry.RoleKind, "Auditor", AccessLevels.Read, "rule", DateTimeOffset.UnixEpoch);
    BundleAccessEntry service = new(Guid.NewGuid(), "service", "Import", AccessLevels.Read, "rule", DateTimeOffset.UnixEpoch);
    AnswerAccess(OwnerManage, StaffRead, ColleagueWrite, role, service);
    AccessListViewModel list = Create();
    Assert.Null(list.Summary);

    await list.LoadAsync();

    Assert.Equal(new AccessSummary(2, 1, 1, 1), list.Summary);
  }

  [Fact]
  public async Task Remove_Saved_TheSummaryFollowsTheAnswer()
  {
    AnswerAccess(OwnerManage, StaffRead);
    AnswerUpdate(OwnerManage);
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.RemoveCommand.ExecuteAsync(list.Entries[1]);

    Assert.Equal(new AccessSummary(1, 0, 0, 0), list.Summary);
  }

  [Fact]
  public async Task LoadAsync_OneManageEntry_CannotBeRemovedAndSaysWhy()
  {
    AnswerAccess(OwnerManage, StaffRead);
    AccessListViewModel list = Create();

    await list.LoadAsync();

    AccessEntryItem owner = list.Entries[0];
    Assert.Equal((false, AccessEntryItem.LastManageTip), (owner.CanRemove, owner.RemoveToolTip));
    Assert.Equal((true, AccessEntryItem.RemoveTip), (list.Entries[1].CanRemove, list.Entries[1].RemoveToolTip));
  }

  [Fact]
  public async Task Remove_UploadDefault_NamesItInRemoveAndSendsTheRest()
  {
    AnswerAccess(OwnerManage, StaffRead);
    AnswerUpdate(OwnerManage);
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.RemoveCommand.ExecuteAsync(list.Entries[1]);

    Assert.Equal([new AccessChange(Owner, AccessLevels.Manage)], _sentEntries);
    Assert.Equal([Staff], _sentRemove);
    Assert.Equal(["Ada"], list.Entries.Select(e => e.DisplayName));
  }

  [Fact]
  public async Task Remove_PersonsEntry_LeavesItOut()
  {
    AnswerAccess(OwnerManage, ColleagueWrite);
    AnswerUpdate(OwnerManage);
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.RemoveCommand.ExecuteAsync(list.Entries[1]);

    Assert.Equal([new AccessChange(Owner, AccessLevels.Manage)], _sentEntries);
    Assert.Empty(_sentRemove ?? throw new InvalidOperationException("Nothing sent."));
  }

  [Fact]
  public async Task Remove_LastManage_SendsNothing()
  {
    AnswerAccess(OwnerManage);
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.RemoveCommand.ExecuteAsync(list.Entries[0]);

    Assert.Null(_sentEntries);
  }

  [Fact]
  public async Task LevelIndex_Changed_SendsTheWholeListWithTheNewLevel()
  {
    AnswerAccess(OwnerManage, StaffRead);
    AnswerUpdate(OwnerManage, StaffRead with { Level = AccessLevels.Write, Source = BundleAccessEntry.PersonSource });
    AccessListViewModel list = Create();
    await list.LoadAsync();

    list.Entries[1].LevelIndex = 1;

    await WaitUntilAsync(() => _sentEntries is not null && !list.IsBusy);
    Assert.Equal([new AccessChange(Owner, AccessLevels.Manage), new AccessChange(Staff, AccessLevels.Write)], _sentEntries);
    Assert.Equal(1, list.Entries[1].LevelIndex);
  }

  [Fact]
  public async Task Search_Text_ShowsWhoIsNotListedYet()
  {
    AnswerAccess(OwnerManage, StaffRead);
    PrincipalSummary colleague = new(Colleague, BundleAccessEntry.UserKind, "Bo");
    _api.Setup(a => a.SearchPrincipalsAsync("b", AccessListViewModel.SearchLimit, It.IsAny<CancellationToken>()))
      .ReturnsAsync([colleague, new PrincipalSummary(Staff, BundleAccessEntry.GroupKind, "Staff")]);
    AccessListViewModel list = Create();
    await list.LoadAsync();
    list.SearchText = " b ";

    await list.SearchCommand.ExecuteAsync(null);

    Assert.Equal([colleague], list.SearchResults);
  }

  [Fact]
  public async Task Add_FoundPrincipal_GivesItRead()
  {
    AnswerAccess(OwnerManage);
    AnswerUpdate(OwnerManage, ColleagueWrite with { Level = AccessLevels.Read });
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.AddCommand.ExecuteAsync(new PrincipalSummary(Colleague, BundleAccessEntry.UserKind, "Bo"));

    Assert.Equal([new AccessChange(Owner, AccessLevels.Manage), new AccessChange(Colleague, AccessLevels.Read)], _sentEntries);
    Assert.Equal(2, list.Entries.Count);
  }

  [Fact]
  public async Task AddGroupById_Id_RegistersItAndGivesItRead()
  {
    AnswerAccess(OwnerManage);
    _api.Setup(a => a.RegisterGroupAsync("night-shift", It.IsAny<CancellationToken>())).ReturnsAsync(new PrincipalSummary(Staff, BundleAccessEntry.GroupKind, "night-shift"));
    AnswerUpdate(OwnerManage, StaffRead with { Source = BundleAccessEntry.PersonSource });
    AccessListViewModel list = Create();
    await list.LoadAsync();
    Assert.False(list.AddGroupByIdCommand.CanExecute(null));
    list.GroupIdText = " night-shift ";

    await list.AddGroupByIdCommand.ExecuteAsync(null);

    Assert.Equal([new AccessChange(Owner, AccessLevels.Manage), new AccessChange(Staff, AccessLevels.Read)], _sentEntries);
    Assert.Equal(string.Empty, list.GroupIdText);
  }

  [Fact]
  public async Task Save_Refused_ShowsTheMessageAndReloads()
  {
    AnswerAccess(OwnerManage, ColleagueWrite);
    _api.Setup(a => a.UpdateBundleAccessAsync(BundleId, It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("Someone must keep Manage on the document.", System.Net.HttpStatusCode.Conflict));
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.RemoveCommand.ExecuteAsync(list.Entries[1]);

    Assert.Equal("Someone must keep Manage on the document.", list.Error);
    Assert.Equal(2, list.Entries.Count);
    _api.Verify(a => a.GetBundleAccessAsync(BundleId, It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  private AccessListViewModel Create() => new(_api.Object, BundleId);

  private void AnswerAccess(params BundleAccessEntry[] entries) =>
    _api.Setup(a => a.GetBundleAccessAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleAccess(entries));

  private void AnswerUpdate(params BundleAccessEntry[] after) =>
    _api.Setup(a => a.UpdateBundleAccessAsync(BundleId, It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .Callback((Guid _, IReadOnlyList<AccessChange> entries, IReadOnlyList<Guid> remove, CancellationToken _) =>
      {
        _sentEntries = entries.ToList();
        _sentRemove = remove.ToList();
      })
      .ReturnsAsync(new BundleAccess(after));

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int i = 0; i < 100 && !condition(); i++)
    {
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    Assert.True(condition());
  }
}