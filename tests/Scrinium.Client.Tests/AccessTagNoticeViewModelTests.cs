using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: the "what changes" notice.
public sealed class AccessTagNoticeViewModelTests
{
  private static readonly AccessTagEffectLine Gets = new("gets", "Engineering gets Write while this tag is on", false, "Engineering", "write", 1);
  private static readonly AccessTagEffectLine YouLose = new("caller_loses", "You will lose Write on this document", true, null, "write", 1);

  [Fact]
  public async Task AskAsync_Confirmed_AnswersTrueAndCloses()
  {
    AccessTagNoticeViewModel notice = new();

    Task<bool> answer = notice.AskAsync("Coding", add: true, [Gets]);
    Assert.True(notice.IsOpen);
    notice.ConfirmCommand.Execute(null);

    Assert.True(await answer);
    Assert.False(notice.IsOpen);
  }

  [Fact]
  public async Task AskAsync_Cancelled_AnswersFalse()
  {
    AccessTagNoticeViewModel notice = new();

    Task<bool> answer = notice.AskAsync("Coding", add: false, [Gets]);
    notice.CancelCommand.Execute(null);

    Assert.False(await answer);
    Assert.False(notice.IsOpen);
  }

  [Fact]
  public async Task AskAsync_AskedAgain_CancelsTheFirstQuestion()
  {
    AccessTagNoticeViewModel notice = new();

    Task<bool> first = notice.AskAsync("Coding", add: true, [Gets]);
    Task<bool> second = notice.AskAsync("Audit", add: true, [Gets]);

    Assert.False(await first);
    Assert.False(second.IsCompleted);
    Assert.True(notice.IsOpen);
    Assert.Equal("Adding \u201CAudit\u201D changes access", notice.Heading);
  }

  [Fact]
  public void AskAsync_LinesAboutTheCaller_ComeFirstAndAreAnnounced()
  {
    AccessTagNoticeViewModel notice = new();

    _ = notice.AskAsync("Coding", add: false, [Gets, YouLose]);

    Assert.Equal([true, false], notice.Lines.Select(l => l.IsAboutCaller));
    Assert.Equal(
      "Removing \u201CCoding\u201D changes access. You will lose Write on this document. Engineering gets Write while this tag is on",
      notice.Announcement);
    Assert.Equal("Remove tag", notice.ConfirmText);
  }

  [Fact]
  public void AskAsync_OwnHeading_ShowsItWithTheConfirmText()
  {
    AccessTagNoticeViewModel notice = new();

    _ = notice.AskAsync("This change affects access", "Apply", []);

    Assert.Equal(("This change affects access", "Apply"), (notice.Heading, notice.ConfirmText));
    Assert.Empty(notice.Lines);
    Assert.Equal("This change affects access", notice.Announcement);
  }

  [Fact]
  public async Task AskAsync_NullLines_Throws()
  {
    AccessTagNoticeViewModel notice = new();

    await Assert.ThrowsAsync<ArgumentNullException>(() => notice.AskAsync("Coding", add: true, null!)); // null! tests the guard.
  }
}