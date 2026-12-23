using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: the access section's rows per source: a tag grant row is read-only, a hand-off row is removed by
// its id, a principal with several rows shows its effective level once, and only direct rows are sent back.
public sealed class AccessListRowsBySourceTests
{
  private static readonly Guid BundleId = Guid.Parse("55555555-5555-5555-5555-555555555555");
  private static readonly Guid Owner = Guid.Parse("a11ce000-0000-4000-8000-000000000001");
  private static readonly Guid Coding = Guid.Parse("c0d10000-0000-4000-8000-000000000003");
  private static readonly Guid CodingTag = Guid.Parse("7a900000-0000-4000-8000-000000000009");
  private static readonly Guid HandOffRowId = Guid.Parse("40000000-0000-4000-8000-0000000000f1");

  private static readonly BundleAccessEntry OwnerManage = new(Owner, BundleAccessEntry.UserKind, "Ada", AccessLevels.Manage, BundleAccessEntry.PersonSource, DateTimeOffset.UnixEpoch, Guid.NewGuid());
  private static readonly BundleAccessEntry CodingRead = new(Coding, BundleAccessEntry.GroupKind, "Coding", AccessLevels.Read, BundleAccessEntry.PersonSource, DateTimeOffset.UnixEpoch, Guid.NewGuid());
  private static readonly BundleAccessEntry CodingFromTag = new(Coding, BundleAccessEntry.GroupKind, "Coding", AccessLevels.Write, BundleAccessEntry.TagGrantSource, DateTimeOffset.UnixEpoch, Guid.NewGuid(), CodingTag, "Coding", Editable: false);
  private static readonly BundleAccessEntry CodingHandOff = new(Coding, BundleAccessEntry.GroupKind, "Coding", AccessLevels.Read, BundleAccessEntry.TagHandOffSource, DateTimeOffset.UnixEpoch, HandOffRowId, CodingTag, "Coding");

  private readonly Mock<IScriniumApiClient> _api = new();

  [Fact]
  public async Task LoadAsync_TagGrantRow_IsReadOnlyWithTheTagAsSource()
  {
    AnswerAccess(OwnerManage, CodingFromTag);
    AccessListViewModel list = Create();

    await list.LoadAsync();

    AccessEntryItem row = list.Entries[1];
    Assert.Equal("from tag Coding", row.SourceText);
    Assert.True(row.IsFromTag);
    Assert.False(row.IsLevelEditable);
    Assert.False(row.CanRemove);
    Assert.Equal(AccessEntryItem.FromTagTip, row.RemoveToolTip);
    Assert.Equal(AccessEntryItem.FromTagTip, row.RowToolTip);
  }

  [Fact]
  public async Task LoadAsync_HandOffRow_IsRemovableButItsLevelIsFixed()
  {
    AnswerAccess(OwnerManage, CodingHandOff);
    AccessListViewModel list = Create();

    await list.LoadAsync();

    AccessEntryItem row = list.Entries[1];
    Assert.Equal("kept after hand-off from Coding", row.SourceText);
    Assert.True(row.IsHandOff);
    Assert.True(row.CanRemove);
    Assert.False(row.IsLevelEditable);
    Assert.Null(row.RowToolTip);
  }

  [Fact]
  public async Task LoadAsync_SeveralRowsForOnePrincipal_KeepsThemTogetherAndShowsTheEffectiveLevelOnTheFirst()
  {
    AnswerAccess(CodingRead, OwnerManage, CodingFromTag);
    AccessListViewModel list = Create();

    await list.LoadAsync();

    Assert.Equal(
      [("Coding", "Effective: Write"), ("Coding", null), ("Ada", null)],
      list.Entries.Select(e => (e.DisplayName, e.EffectiveLevelText)));
    Assert.True(list.Entries[0].HasEffectiveLevel);
    Assert.Equal(new AccessSummary(1, 1, 0, 0), list.Summary);
  }

  [Fact]
  public async Task Remove_HandOffRow_SendsItsIdAndOnlyTheDirectRows()
  {
    AnswerAccess(OwnerManage, CodingFromTag, CodingHandOff);
    List<AccessChange>? sent = null;
    List<Guid>? sentRows = null;
    _api.Setup(a => a.UpdateBundleAccessAsync(BundleId, It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .Callback<Guid, IReadOnlyList<AccessChange>, IReadOnlyList<Guid>, IReadOnlyList<Guid>, CancellationToken>((_, entries, _, rows, _) =>
      {
        sent = entries.ToList();
        sentRows = rows.ToList();
      })
      .ReturnsAsync(new BundleAccess([OwnerManage, CodingFromTag]));
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.RemoveCommand.ExecuteAsync(list.Entries.Single(e => e.IsHandOff));

    Assert.Equal([new AccessChange(Owner, AccessLevels.Manage)], sent);
    Assert.Equal([HandOffRowId], sentRows);
    Assert.Equal(2, list.Entries.Count);
  }

  [Fact]
  public async Task Remove_TagGrantRow_SendsNothing()
  {
    AnswerAccess(OwnerManage, CodingFromTag);
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.RemoveCommand.ExecuteAsync(list.Entries[1]);

    _api.Verify(a => a.UpdateBundleAccessAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    _api.Verify(a => a.UpdateBundleAccessAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task LevelChanged_DirectRowBesideATagRow_SendsOnlyDirectRows()
  {
    AnswerAccess(OwnerManage, CodingRead, CodingFromTag);
    List<AccessChange>? sent = null;
    _api.Setup(a => a.UpdateBundleAccessAsync(BundleId, It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .Callback<Guid, IReadOnlyList<AccessChange>, IReadOnlyList<Guid>, CancellationToken>((_, entries, _, _) => sent = entries.ToList())
      .ReturnsAsync(new BundleAccess([OwnerManage, CodingRead with { Level = AccessLevels.Write }, CodingFromTag]));
    AccessListViewModel list = Create();
    await list.LoadAsync();

    list.Entries.Single(e => e.PrincipalId == Coding && e.Entry.IsDirect).LevelIndex = 1;
    await WaitUntilAsync(() => sent is not null);

    Assert.Equal([new AccessChange(Owner, AccessLevels.Manage), new AccessChange(Coding, AccessLevels.Write)], sent);
  }

  [Fact]
  public async Task Search_GroupWithOnlyATagRow_IsStillOfferedForADirectRow()
  {
    AnswerAccess(OwnerManage, CodingFromTag);
    PrincipalSummary coding = new(Coding, "group", "Coding");
    _api.Setup(a => a.SearchPrincipalsAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([coding]);
    AccessListViewModel list = Create();
    await list.LoadAsync();

    await list.SearchCommand.ExecuteAsync(null);

    Assert.Equal([coding], list.SearchResults);
  }

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int i = 0; i < 100 && !condition(); i++)
    {
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    Assert.True(condition());
  }

  private AccessListViewModel Create() => new(_api.Object, BundleId);

  private void AnswerAccess(params BundleAccessEntry[] entries) =>
    _api.Setup(a => a.GetBundleAccessAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleAccess(entries));
}