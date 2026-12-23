using Scrinium.Client.Api;
using Scrinium.Client.Processing;

namespace Scrinium.Client.Tests.Processing;

public class UploadTimelineTests
{
  [Fact]
  public void For_InProgress_ListsEventsInOrderThenTheCurrentStepThenWhatIsLeft()
  {
    UploadEntry entry = UploadTestData.Entry(stage: "OCR") with
    {
      Progress = new UploadProgress(14, 38),
      Stages = [new UploadStage("Received", "done"), new UploadStage("Split", "done"), new UploadStage("OCR", "active"), new UploadStage("Attach", "pending"), new UploadStage("Indexed", "pending")],
    };
    UploadDetails details = new(entry,
    [
      new UploadEvent(UploadTestData.UploadedAt.AddSeconds(7), UploadEvent.StageFinishedKind, "Split", "38 pages"),
      new UploadEvent(UploadTestData.UploadedAt, UploadEvent.ReceivedKind, "Received", null),
    ]);

    IReadOnlyList<TimelineEntry> lines = UploadTimeline.For(details, TimeZoneInfo.Utc);

    Assert.Equal(
      [
        new TimelineEntry(UploadText.Received, "14:06:02", TimelineEntryKind.Done),
        new TimelineEntry("Split: 38 pages", "14:06:09", TimelineEntryKind.Done),
        new TimelineEntry("OCR: 14 of 38 pages", null, TimelineEntryKind.Active),
        new TimelineEntry("Attach", null, TimelineEntryKind.Pending),
        new TimelineEntry(UploadText.Searchable, null, TimelineEntryKind.Pending),
      ],
      lines);
  }

  [Fact]
  public void For_Failed_EndsWithTheFailureAndNoStepsLeft()
  {
    UploadEntry entry = UploadTestData.Entry(state: UploadEntry.FailedState);
    UploadDetails details = new(entry,
    [
      new UploadEvent(UploadTestData.UploadedAt, UploadEvent.ReceivedKind, "Received", null),
      new UploadEvent(UploadTestData.UploadedAt.AddSeconds(3), UploadEvent.RetryScheduledKind, "Split", "Attempt 1 failed; trying again"),
      new UploadEvent(UploadTestData.UploadedAt.AddSeconds(9), UploadEvent.FailedKind, "Split", "The PDF is damaged."),
    ]);

    IReadOnlyList<TimelineEntry> lines = UploadTimeline.For(details, TimeZoneInfo.Utc);

    Assert.Equal([TimelineEntryKind.Done, TimelineEntryKind.Retry, TimelineEntryKind.Failed], lines.Select(l => l.Kind));
    Assert.Equal("Failed at Split: The PDF is damaged.", lines[^1].Text);
  }

  [Fact]
  public void For_ProcessingWithoutPages_ShowsTheStepAsActive()
  {
    UploadEntry entry = UploadTestData.Entry(stage: "Split") with { Stages = [] };

    TimelineEntry line = Assert.Single(UploadTimeline.For(new UploadDetails(entry, []), TimeZoneInfo.Utc));

    Assert.Equal(new TimelineEntry("Splitting into pages", null, TimelineEntryKind.Active), line);
  }
}