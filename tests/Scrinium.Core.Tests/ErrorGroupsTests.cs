using Scrinium.Core.Health;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class ErrorGroupsTests
{
  private static readonly DateTime At = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);

  [Theory]
  [InlineData("Timeout after 30012 ms on sheet 4f2c9a1e-0b6d-4c1e-9a77-0e2b3c4d5e6f", "Timeout after <n> ms on sheet <id>")]
  [InlineData("Timeout after 912ms on sheet 019411aa0b6d4c1e9a770e2b3c4d5e6f", "Timeout after <n>ms on sheet <id>")]
  [InlineData("Field 'title' changed to \"keyword\" in `scrinium-20261223`", "Field <value> changed to <value> in <value>")]
  [InlineData("HttpRequestException: POST scrinium/_bulk failed with 503: blob 9f86d081884c", "HttpRequestException: POST scrinium/_bulk failed with <n>: blob <id>")]
  [InlineData("Http2Exception: stream 7 reset", "Http2Exception: stream <n> reset")]
  [InlineData("  first line  \n  stack trace at X.Y()", "first line")]
  [InlineData("Page 4.5   of   7", "Page <n> of <n>")]
  public void KeyOf_Message_ReplacesIdsNumbersAndQuotes(string error, string expected)
  {
    Assert.Equal(expected, ErrorGroups.KeyOf(error));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void KeyOf_NullOrBlank_IsNoMessage(string? error)
  {
    Assert.Equal(ErrorGroups.NoMessage, ErrorGroups.KeyOf(error));
  }

  [Fact]
  public void KeyOf_DifferentMessages_StayApart()
  {
    Assert.NotEqual(ErrorGroups.KeyOf("Connection refused on sheet 1"), ErrorGroups.KeyOf("Mapping conflict on sheet 1"));
  }

  [Fact]
  public void KeyOf_LongMessage_IsCut()
  {
    Assert.Equal(ErrorGroups.MaxKeyLength, ErrorGroups.KeyOf(new string('x', 1000)).Length);
  }

  [Fact]
  public void GroupDeadLetters_SameReason_OneGroupWithCountTimesAndTypes()
  {
    IReadOnlyList<DeadLetterGroup> groups = ErrorGroups.GroupDeadLetters(
    [
      Letter("Timeout after 10 ms", At, "SheetIndexed"),
      Letter("Timeout after 20 ms", At.AddMinutes(5), "BundleIndexed"),
      Letter("Refused", At.AddMinutes(1), "SheetIndexed"),
    ]);

    Assert.Collection(
      groups,
      g => Assert.Equal(("Timeout after <n> ms", "Timeout after 20 ms", 2, At, At.AddMinutes(5)), (g.Key, g.Sample, g.Count, g.FirstSeen, g.LastSeen)),
      g => Assert.Equal(("Refused", 1), (g.Key, g.Count)));
    Assert.Equal(["BundleIndexed", "SheetIndexed"], groups[0].MessageTypes);
  }

  [Fact]
  public void GroupDeadLetters_Empty_IsEmpty()
  {
    Assert.Empty(ErrorGroups.GroupDeadLetters([]));
  }

  [Fact]
  public void GroupFailures_SameReasonOtherStage_StayApart()
  {
    IReadOnlyList<FailureGroup> groups = ErrorGroups.GroupFailures(
    [
      new FailedJob(IngestionStage.Ocr, "Timeout after 5 s", At),
      new FailedJob(IngestionStage.Ocr, "Timeout after 9 s", At.AddHours(1)),
      new FailedJob(IngestionStage.Split, "Timeout after 5 s", At),
    ]);

    Assert.Collection(
      groups,
      g => Assert.Equal((IngestionStage.Ocr, "Timeout after <n> s", 2, At, At.AddHours(1)), (g.Stage, g.Key, g.Count, g.FirstSeen, g.LastSeen)),
      g => Assert.Equal((IngestionStage.Split, 1), (g.Stage, g.Count)));
  }

  private static DeadLetter Letter(string error, DateTime at, string type) =>
    new(Identity.FromGuid(Guid.NewGuid()), "search-indexer", type, null, null, 5, error, at);
}