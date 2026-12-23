using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.Tests.Metadata;

public sealed class MetadataListsTests
{
  private static readonly TagSummary Zebra = new(Guid.NewGuid(), "zebra", "teal", null, false);
  private static readonly TagSummary Alpha = new(Guid.NewGuid(), "Alpha", "red", null, true);
  private static readonly DocumentTypeSummary Contract = new(Guid.NewGuid(), "Contract", null, false);
  private static readonly DocumentTypeSummary Archived = new(Guid.NewGuid(), "Archived type", null, true);

  [Fact]
  public async Task LoadAsync_BothLists_SortedByNameWithActiveSubsetsAndChangedRaised()
  {
    Mock<IScriniumApiClient> api = Api();
    MetadataLists lists = new(api.Object, new FakeTimeProvider());
    int changed = 0;
    lists.Changed += (_, _) => changed++;

    bool loaded = await lists.LoadAsync(TestContext.Current.CancellationToken);

    Assert.True(loaded);
    Assert.Equal([Alpha, Zebra], lists.Tags);
    Assert.Equal([Zebra], lists.ActiveTags);
    Assert.Equal([Archived, Contract], lists.DocumentTypes);
    Assert.Equal([Contract], lists.ActiveDocumentTypes);
    Assert.Same(Zebra, lists.FindTag(Zebra.Id));
    Assert.Same(Contract, lists.FindDocumentType(Contract.Id));
    Assert.Null(lists.FindTag(Guid.NewGuid()));
    Assert.Equal(1, changed);
  }

  [Fact]
  public async Task LoadAsync_SecondTime_SendsTheETagsAndKeepsTheListsOn304WithoutChanged()
  {
    Mock<IScriniumApiClient> api = Api();
    MetadataLists lists = new(api.Object, new FakeTimeProvider());
    await lists.LoadAsync(TestContext.Current.CancellationToken);
    api.Setup(a => a.GetTagsAsync("t1", It.IsAny<CancellationToken>())).ReturnsAsync((MetadataList<TagSummary>?)null);
    api.Setup(a => a.GetDocumentTypesAsync("d1", It.IsAny<CancellationToken>())).ReturnsAsync((MetadataList<DocumentTypeSummary>?)null);
    int changed = 0;
    lists.Changed += (_, _) => changed++;

    await lists.LoadAsync(TestContext.Current.CancellationToken);

    Assert.Equal([Alpha, Zebra], lists.Tags);
    Assert.Equal(0, changed);
    api.Verify(a => a.GetTagsAsync("t1", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RefreshAsync_WithinAMinute_AsksNothing_AfterAMinute_Asks()
  {
    Mock<IScriniumApiClient> api = Api();
    FakeTimeProvider time = new();
    MetadataLists lists = new(api.Object, time);
    await lists.RefreshAsync(TestContext.Current.CancellationToken);

    time.Advance(TimeSpan.FromSeconds(59));
    await lists.RefreshAsync(TestContext.Current.CancellationToken);
    api.Verify(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);

    time.Advance(TimeSpan.FromSeconds(1));
    await lists.RefreshAsync(TestContext.Current.CancellationToken);
    api.Verify(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task LoadAsync_ApiFails_ReturnsFalseAndKeepsTheOldLists()
  {
    Mock<IScriniumApiClient> api = Api();
    MetadataLists lists = new(api.Object, new FakeTimeProvider());
    await lists.LoadAsync(TestContext.Current.CancellationToken);
    api.Setup(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("down"));

    bool loaded = await lists.LoadAsync(TestContext.Current.CancellationToken);

    Assert.False(loaded);
    Assert.Equal([Alpha, Zebra], lists.Tags);
  }

  [Fact]
  public async Task Clear_AfterLoad_EmptiesBothAndTheNextLoadSendsNoETag()
  {
    Mock<IScriniumApiClient> api = Api();
    MetadataLists lists = new(api.Object, new FakeTimeProvider());
    await lists.LoadAsync(TestContext.Current.CancellationToken);

    lists.Clear();
    await lists.LoadAsync(TestContext.Current.CancellationToken);

    api.Verify(a => a.GetTagsAsync(null, It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public void Clear_Empty_RaisesChanged()
  {
    MetadataLists lists = new(new Mock<IScriniumApiClient>().Object, new FakeTimeProvider());
    bool changed = false;
    lists.Changed += (_, _) => changed = true;

    lists.Clear();

    Assert.True(changed);
    Assert.Empty(lists.Tags);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new MetadataLists(null!, TimeProvider.System)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MetadataLists(new Mock<IScriniumApiClient>().Object, null!)); // null! tests the guard.
  }

  private static Mock<IScriniumApiClient> Api()
  {
    Mock<IScriniumApiClient> api = new();
    api.Setup(a => a.GetTagsAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([Zebra, Alpha], "t1"));
    api.Setup(a => a.GetDocumentTypesAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([Contract, Archived], "d1"));
    return api;
  }
}