using System.Net;
using Moq;
using Scrinium.Client.Api;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class LiveCheckRunnerTests
{
  [Fact]
  public async Task RunAsync_AllPass_RunsEachInOrderAndReportsTheDescriptions()
  {
    ILiveCheck[] checks = [Check("first"), Check("second")];
    List<string> ran = [];

    IReadOnlyList<CheckResult> results = await LiveCheckRunner.RunAsync(checks, null, check =>
    {
      ran.Add(check.Name);
      return Task.CompletedTask;
    });

    Assert.Equal(["first", "second"], ran);
    Assert.Equal([new CheckResult("first", true, "checks first"), new CheckResult("second", true, "checks second")], results);
  }

  [Fact]
  public async Task RunAsync_CheckFails_RecordsWhyAndRunsTheNext()
  {
    ILiveCheck[] checks = [Check("broken"), Check("api"), Check("fine")];

    IReadOnlyList<CheckResult> results = await LiveCheckRunner.RunAsync(checks, null, check => check.Name switch
    {
      "broken" => throw new LiveCheckFailedException("The label reads 'Page 1 of 3'."),
      "api" => throw new ScriniumApiException("The API cannot be reached.", HttpStatusCode.ServiceUnavailable),
      _ => Task.CompletedTask,
    });

    Assert.Collection(
      results,
      r => Assert.Equal(new CheckResult("broken", false, "The label reads 'Page 1 of 3'."), r),
      r => Assert.Equal(new CheckResult("api", false, "API call failed: The API cannot be reached."), r),
      r => Assert.True(r.Passed));
  }

  [Fact]
  public async Task RunAsync_Only_RunsJustThatCheckIgnoringCase()
  {
    ILiveCheck[] checks = [Check("search-and-open"), Check("thumbnails")];
    List<string> ran = [];

    IReadOnlyList<CheckResult> results = await LiveCheckRunner.RunAsync(checks, "THUMBNAILS", check =>
    {
      ran.Add(check.Name);
      return Task.CompletedTask;
    });

    Assert.Equal(["thumbnails"], ran);
    Assert.Single(results);
  }

  [Fact]
  public async Task RunAsync_OnlyUnknown_ThrowsListingTheChecks()
  {
    ILiveCheck[] checks = [Check("search-and-open"), Check("thumbnails")];

    ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(
      () => LiveCheckRunner.RunAsync(checks, "nope", _ => Task.CompletedTask));

    Assert.Contains("search-and-open, thumbnails", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_OtherException_StopsTheRun()
  {
    ILiveCheck[] checks = [Check("buggy"), Check("never")];

    await Assert.ThrowsAsync<InvalidOperationException>(
      () => LiveCheckRunner.RunAsync(checks, null, _ => throw new InvalidOperationException("bug in the tool")));
  }

  private static ILiveCheck Check(string name)
  {
    Mock<ILiveCheck> check = new();
    check.Setup(c => c.Name).Returns(name);
    check.Setup(c => c.Description).Returns("checks " + name);
    return check.Object;
  }
}