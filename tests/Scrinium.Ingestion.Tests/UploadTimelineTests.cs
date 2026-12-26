using System.Net.Http;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Ingestion.Tests;

// API-2: what the pipeline records for the Processing screen: the timeline's events, the stage a job
// failed at, and OCR progress.
public sealed class UploadTimelineTests : IDisposable
{
  private static readonly byte[] DocxBytes = Encoding.ASCII.GetBytes("PK\u0003\u0004 synthetic docx");

  private readonly IngestionHarness _harness = new();

  private Scrinium.Infrastructure.Persistence.ScriniumDbContext Db => _harness.Db;

  [Fact]
  public async Task ProcessNextAsync_Pdf_RecordsReceiptAndEachStageWithItsDetail()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("a.pdf");

    await _harness.ProcessAllAsync();

    List<IngestionJobEvent> events = await EventsAsync(accepted);
    Assert.Equal(
      [
        (IngestionJobEventKind.Received, (IngestionStage?)null, (string?)null),
        (IngestionJobEventKind.StageFinished, IngestionStage.Split, "2 pages"),
        (IngestionJobEventKind.StageFinished, IngestionStage.Extract, "Text layer on 2 of 2 pages"),
        (IngestionJobEventKind.StageFinished, IngestionStage.Barcodes, "No barcodes found"),
        (IngestionJobEventKind.StageFinished, IngestionStage.Ocr, "No pages needed OCR"),
        (IngestionJobEventKind.StageFinished, IngestionStage.Attach, "2 sheets in document 10423"),
      ],
      events.Select(e => (e.Kind, e.Stage, e.Detail)));
    Assert.Equal(IngestionHarness.Start.UtcDateTime, events[0].At);
  }

  [Fact]
  public async Task ProcessNextAsync_ScanWithoutTextLayer_RecordsOcrAndClearsItsProgress()
  {
    _harness.PageTexts.PageCount = 0;
    IngestionAccepted accepted = await _harness.UploadAsync("scan.pdf");
    List<(int? Done, int? Total)> seen = [];
    _harness.Ocr.BeforeEach = _ =>
    {
      IngestionJob job = Db.IngestionJobs.AsNoTracking().Single();
      seen.Add((job.ProgressDone, job.ProgressTotal));
    };

    await _harness.ProcessAllAsync();

    // Read before each page: none done, then one of two.
    Assert.Equal([(null, null), (1, 2)], seen);
    IngestionJob done = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(((int?)null, (int?)null), (done.ProgressDone, done.ProgressTotal));
    List<IngestionJobEvent> events = await EventsAsync(accepted);
    Assert.Contains(events, e => e.Stage == IngestionStage.Extract && e.Detail == "No text layer");
    Assert.Contains(events, e => e.Stage == IngestionStage.Ocr && e.Detail == "Read 2 pages by OCR");
  }

  [Fact]
  public async Task ProcessNextAsync_Docx_RecordsTheConversion()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("Report.docx", content: DocxBytes, contentType: ContentTypes.Docx);

    await _harness.ProcessAllAsync();

    IngestionJobEvent convert = (await EventsAsync(accepted))[1];
    Assert.Equal((IngestionJobEventKind.StageFinished, (IngestionStage?)IngestionStage.Convert, "Converted to PDF"), (convert.Kind, convert.Stage, convert.Detail));
  }

  [Fact]
  public async Task ProcessNextAsync_Rejected_RecordsTheFailureAndTheStage()
  {
    _harness.Converter.Failures.Enqueue(new IngestionRejectedException("Password-protected files are not accepted."));
    IngestionAccepted accepted = await _harness.UploadAsync("Report.docx", content: DocxBytes, contentType: ContentTypes.Docx);

    await _harness.ProcessAllAsync();

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, (IngestionStage?)IngestionStage.Convert), (job.Stage, job.FailedStage));
    IngestionJobEvent failed = (await EventsAsync(accepted))[^1];
    Assert.Equal((IngestionJobEventKind.Failed, (IngestionStage?)IngestionStage.Convert, "Password-protected files are not accepted."), (failed.Kind, failed.Stage, failed.Detail));
  }

  [Fact]
  public async Task ProcessNextAsync_FailedAttempt_RecordsTheRetryWithoutTheError()
  {
    _harness.Converter.Failures.Enqueue(new HttpRequestException("connection refused by gotenberg:3000"));
    IngestionAccepted accepted = await _harness.UploadAsync("Report.docx", content: DocxBytes, contentType: ContentTypes.Docx);

    await _harness.ProcessAllAsync();

    IngestionJobEvent retry = (await EventsAsync(accepted))[^1];
    Assert.Equal((IngestionJobEventKind.RetryScheduled, (IngestionStage?)IngestionStage.Convert, "Attempt 1 failed; trying again"), (retry.Kind, retry.Stage, retry.Detail));
  }

  [Fact]
  public async Task ProcessNextAsync_FailedWithoutReason_RecordsTheGenericMessage()
  {
    _harness.Converter.Failures.Enqueue(new InvalidOperationException("internal detail"));
    IngestionAccepted accepted = await _harness.UploadAsync("Report.docx", content: DocxBytes, contentType: ContentTypes.Docx);
    for (int i = 1; i < IngestionRetry.MaxAttempts; i++)
    {
      _harness.Converter.Failures.Enqueue(new InvalidOperationException("internal detail"));
    }

    for (int i = 0; i < IngestionRetry.MaxAttempts; i++)
    {
      await _harness.ProcessAllAsync();
      _harness.Time.Advance(TimeSpan.FromHours(1));
    }

    IngestionJobEvent failed = (await EventsAsync(accepted))[^1];
    Assert.Equal((IngestionJobEventKind.Failed, UploadStatus.GenericError), (failed.Kind, failed.Detail));
  }

  public void Dispose() => _harness.Dispose();

  private async Task<List<IngestionJobEvent>> EventsAsync(IngestionAccepted accepted) =>
    (await _harness.Jobs.GetEventsAsync(accepted.JobId, TestContext.Current.CancellationToken)).ToList();
}