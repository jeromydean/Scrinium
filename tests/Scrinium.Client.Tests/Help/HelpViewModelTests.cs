using Moq;
using Scrinium.Client.Help;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Help;

public sealed class HelpViewModelTests
{
  private static readonly Uri GuideUrl = new("https://docs.example/guide");
  private static readonly ThirdPartyNotice Overview = new("Overview", "README.md");
  private static readonly ThirdPartyNotice Dock = new("dock.txt", "licenses/dock.txt");

  [Fact]
  public void Constructor_Values_ExposesTheGuideVersionAndShortcuts()
  {
    HelpViewModel help = new(GuideUrl, new Mock<IThirdPartyNotices>().Object, "1.0.0 (abc1234)");

    Assert.Equal(GuideUrl, help.UserGuideUrl);
    Assert.Equal("Version 1.0.0 (abc1234)", help.VersionText);
    Assert.Same(KeyboardShortcuts.Groups, help.ShortcutGroups);
  }

  [Fact]
  public async Task LoadNoticesCommand_Notices_ListsThemOnceAndShowsTheFirstText()
  {
    Mock<IThirdPartyNotices> notices = Notices();
    HelpViewModel help = new(GuideUrl, notices.Object, "1.0.0");

    await help.LoadNoticesCommand.ExecuteAsync(null);
    await help.LoadNoticesCommand.ExecuteAsync(null);
    await help.NoticeTextLoading;

    Assert.Equal([Overview, Dock], help.Notices);
    Assert.Equal(Overview, help.SelectedNotice);
    Assert.Equal("Overview text", help.NoticeText);
    Assert.False(help.HasNoticeError);
    notices.Verify(n => n.ListAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SelectedNotice_Changed_ShowsItsText()
  {
    HelpViewModel help = new(GuideUrl, Notices().Object, "1.0.0");
    await help.LoadNoticesCommand.ExecuteAsync(null);

    help.SelectedNotice = Dock;
    await help.NoticeTextLoading;

    Assert.Equal("Dock text", help.NoticeText);
  }

  [Fact]
  public async Task SelectedNotice_Cleared_EmptiesTheText()
  {
    HelpViewModel help = new(GuideUrl, Notices().Object, "1.0.0");
    await help.LoadNoticesCommand.ExecuteAsync(null);
    await help.NoticeTextLoading;

    help.SelectedNotice = null;
    await help.NoticeTextLoading;

    Assert.Equal(string.Empty, help.NoticeText);
  }

  [Fact]
  public async Task LoadNoticesCommand_NoneShipped_SaysSo()
  {
    Mock<IThirdPartyNotices> notices = new();
    notices.Setup(n => n.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
    HelpViewModel help = new(GuideUrl, notices.Object, "1.0.0");

    await help.LoadNoticesCommand.ExecuteAsync(null);

    Assert.True(help.HasNoticeError);
    Assert.Equal("The third-party notices were not found next to the app.", help.NoticeError);
  }

  [Fact]
  public async Task LoadNoticesCommand_ListingFails_ShowsTheError()
  {
    Mock<IThirdPartyNotices> notices = new();
    notices.Setup(n => n.ListAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("disk gone"));
    HelpViewModel help = new(GuideUrl, notices.Object, "1.0.0");

    await help.LoadNoticesCommand.ExecuteAsync(null);

    Assert.Equal("The third-party notices could not be listed: disk gone", help.NoticeError);
    Assert.Empty(help.Notices);
  }

  [Fact]
  public async Task SelectedNotice_ReadFails_ShowsTheErrorWithItsName()
  {
    Mock<IThirdPartyNotices> notices = Notices();
    notices.Setup(n => n.ReadAsync(Dock, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("locked"));
    HelpViewModel help = new(GuideUrl, notices.Object, "1.0.0");
    await help.LoadNoticesCommand.ExecuteAsync(null);

    help.SelectedNotice = Dock;
    await help.NoticeTextLoading;

    Assert.Equal("dock.txt could not be read: locked", help.NoticeError);
    Assert.Equal(string.Empty, help.NoticeText);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    IThirdPartyNotices notices = new Mock<IThirdPartyNotices>().Object;
    Assert.Throws<ArgumentNullException>(() => new HelpViewModel(null!, notices, "1")); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new HelpViewModel(GuideUrl, null!, "1")); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new HelpViewModel(GuideUrl, notices, null!)); // null! tests the guard.
  }

  [Fact]
  public void KeyboardShortcuts_Groups_AreNonEmptyWithKeysAndActions()
  {
    Assert.Equal(["Anywhere", "Search", "Results", "Document"], KeyboardShortcuts.Groups.Select(g => g.Title));
    Assert.All(KeyboardShortcuts.Groups.SelectMany(g => g.Shortcuts), s =>
    {
      Assert.False(string.IsNullOrWhiteSpace(s.Keys));
      Assert.False(string.IsNullOrWhiteSpace(s.Action));
    });
  }

  private static Mock<IThirdPartyNotices> Notices()
  {
    Mock<IThirdPartyNotices> notices = new();
    notices.Setup(n => n.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Overview, Dock]);
    notices.Setup(n => n.ReadAsync(Overview, It.IsAny<CancellationToken>())).ReturnsAsync("Overview text");
    notices.Setup(n => n.ReadAsync(Dock, It.IsAny<CancellationToken>())).ReturnsAsync("Dock text");
    return notices;
  }
}