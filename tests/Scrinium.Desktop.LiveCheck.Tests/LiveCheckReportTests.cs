namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class LiveCheckReportTests
{
  [Fact]
  public void Lines_AllPassed_ListsEachAndSaysPassed()
  {
    CheckResult[] results = [new("search-and-open", true, "search works"), new("thumbnails", true, "strip works")];

    Assert.Equal(
      ["  PASS  search-and-open: search works", "  PASS  thumbnails: strip works", "UI live check passed (2 check(s))."],
      LiveCheckReport.Lines(results));
    Assert.Equal(LiveCheckReport.Passed, LiveCheckReport.ExitCode(results));
  }

  [Fact]
  public void Lines_OneFailed_MarksItAndSaysFailed()
  {
    CheckResult[] results = [new("search-and-open", true, "search works"), new("thumbnails", false, "Thumbnail 2 shows no image.")];

    Assert.Equal(
      ["  PASS  search-and-open: search works", "  FAIL  thumbnails: Thumbnail 2 shows no image.", "UI live check FAILED (1 of 2 check(s))."],
      LiveCheckReport.Lines(results));
    Assert.Equal(LiveCheckReport.Failed, LiveCheckReport.ExitCode(results));
  }

  [Fact]
  public void ExitCode_NothingRan_IsFailed()
  {
    Assert.Equal(LiveCheckReport.Failed, LiveCheckReport.ExitCode([]));
    Assert.Equal("UI live check FAILED (0 of 0 check(s)).", Assert.Single(LiveCheckReport.Lines([])));
  }
}