using Scrinium.Client.Api;
using Scrinium.Client.Processing;

namespace Scrinium.Client.Tests.Processing;

public class UploadTextTests
{
  [Theory]
  [InlineData("processing", "Convert", false, null, "Converting to PDF")]
  [InlineData("processing", "Split", false, null, "Splitting into pages")]
  [InlineData("processing", "Text", false, null, "Reading the text layer")]
  [InlineData("processing", "Barcodes", false, null, "Reading barcodes")]
  [InlineData("processing", "OCR", false, null, "Reading text (OCR)")]
  [InlineData("processing", "Attach", false, null, "Adding to the document")]
  [InlineData("processing", null, false, null, UploadText.Waiting)]
  [InlineData("ready", null, true, null, UploadText.Searchable)]
  [InlineData("ready", null, false, null, UploadText.Indexing)]
  [InlineData("failed", "Split", false, "The PDF is damaged.", "The PDF is damaged.")]
  [InlineData("failed", "Split", false, "  ", UploadText.Failed)]
  [InlineData("failed", "Split", false, null, UploadText.Failed)]
  public void Status_Entry_SaysWhatItDoesOrWhyItFailed(string state, string? stage, bool indexed, string? error, string expected)
  {
    UploadEntry entry = UploadTestData.Entry(state: state, stage: stage, indexed: indexed) with { Error = error };

    Assert.Equal(expected, UploadText.Status(entry));
  }

  [Theory]
  [InlineData("you", "You")]
  [InlineData("You", "You")]
  [InlineData("someone else", "Someone else")]
  public void UploadedBy_Relation_IsCapitalized(string relation, string expected)
  {
    Assert.Equal(expected, UploadText.UploadedBy(relation));
  }

  [Theory]
  [InlineData("active", 14, 38, "OCR 14/38")]
  [InlineData("active", 0, 0, "OCR")]
  [InlineData("done", 38, 38, "OCR")]
  public void Chip_ActiveWithPages_ShowsThePagesDone(string state, int done, int total, string expected)
  {
    Assert.Equal(expected, UploadText.Chip(new UploadStage("OCR", state), new UploadProgress(done, total)));
  }

  [Fact]
  public void Chip_NoProgress_IsTheName()
  {
    Assert.Equal("OCR", UploadText.Chip(new UploadStage("OCR", "active"), null));
  }

  [Fact]
  public void Progress_ProcessingWithPages_SaysPagesOfTotal()
  {
    UploadEntry entry = UploadTestData.Entry(stage: "OCR") with { Progress = new UploadProgress(14, 38) };

    Assert.Equal("OCR: 14 of 38 pages", UploadText.Progress(entry));
    Assert.Null(UploadText.Progress(entry with { State = UploadEntry.ReadyState }));
    Assert.Null(UploadText.Progress(entry with { Progress = null }));
  }

  [Fact]
  public void Summary_Entry_ListsSizePagesDocumentAndUploader()
  {
    UploadEntry entry = UploadTestData.Entry();

    Assert.Equal("2.4 MB · 38 pages · document 10452 · uploaded by you, 22 Dec 2026 14:06", UploadText.Summary(entry, TimeZoneInfo.Utc));
  }

  [Fact]
  public void Summary_UnknownPagesAndGoneBundle_LeavesThemOut()
  {
    UploadEntry entry = UploadTestData.Entry() with { PageCount = null, DocumentNumber = null, UploadedBy = "someone else", SizeBytes = 1 };

    Assert.Equal("1 byte · uploaded by someone else, 22 Dec 2026 14:06", UploadText.Summary(entry, TimeZoneInfo.Utc));
  }

  [Theory]
  [InlineData("application/pdf", "PDF")]
  [InlineData("image/tiff", "TIFF")]
  [InlineData("application/x-unknown", "FILE")]
  [InlineData(null, "FILE")]
  public void TypeLabel_ContentType_IsItsBadge(string? contentType, string expected)
  {
    Assert.Equal(expected, UploadText.TypeLabel(contentType));
  }

  [Theory]
  [InlineData("received", "Received", null, UploadText.Received)]
  [InlineData("stage_finished", "Split", "38 pages", "Split: 38 pages")]
  [InlineData("stage_finished", "Split", null, "Split done")]
  [InlineData("retry_scheduled", "OCR", "Attempt 1 failed; trying again", "OCR: Attempt 1 failed; trying again")]
  [InlineData("retry_scheduled", "OCR", null, "OCR failed; trying again")]
  [InlineData("failed", "Split", "The PDF is damaged.", "Failed at Split: The PDF is damaged.")]
  [InlineData("failed", null, null, "Failed at Processing")]
  [InlineData("restarted", "Split", null, UploadText.Restarted)]
  [InlineData("lease_lost", "OCR", "The processing worker stopped answering; picked up again", "OCR: The processing worker stopped answering; picked up again")]
  [InlineData("lease_lost", "OCR", null, "OCR: picked up again")]
  [InlineData("something_new", "Split", "detail", "detail")]
  public void Event_Kind_IsItsTimelineLine(string kind, string? stage, string? detail, string expected)
  {
    Assert.Equal(expected, UploadText.Event(new UploadEvent(UploadTestData.UploadedAt, kind, stage, detail)));
  }

  [Fact]
  public void Time_Utc_IsHoursMinutesSecondsInTheZone()
  {
    TimeZoneInfo plusTwo = TimeZoneInfo.CreateCustomTimeZone("plus-two", TimeSpan.FromHours(2), "plus-two", "plus-two");

    Assert.Equal("16:06:02", UploadText.Time(UploadTestData.UploadedAt, plusTwo));
  }

  [Theory]
  [InlineData(UploadListFilter.All, 1234, "All  1,234")]
  [InlineData(UploadListFilter.InProgress, 7, "In progress  7")]
  [InlineData(UploadListFilter.Failed, 0, "Failed  0")]
  [InlineData(UploadListFilter.Mine, 41, "Mine  41")]
  public void Tab_FilterAndCount_IsItsLabel(UploadListFilter filter, int count, string expected)
  {
    Assert.Equal(expected, UploadText.Tab(filter, count));
  }
}