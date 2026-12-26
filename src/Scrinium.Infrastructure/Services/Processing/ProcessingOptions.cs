using Scrinium.Core.Ingestion;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>Settings of the processing worker (configuration section <see cref="SectionName"/>).</summary>
public sealed class ProcessingOptions
{
  /// <summary>The configuration section.</summary>
  public const string SectionName = "Processing";

  /// <summary>How long a claimed job stays locked to one worker. Every finished stage renews it.</summary>
  public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(10);

  /// <summary>
  /// How many jobs one process works on at a time. With 2, a small upload doesn't wait behind one long scan (ING-12); each
  /// job can hold a source file and a render child process in memory. Scale out with more processes.
  /// </summary>
  public int Concurrency { get; set; } = 2;

  /// <summary>
  /// How many rendition files (thumbnails and page PDFs) the Split stage stores at once, across all jobs of the process
  /// (STOR-6). At least 1.
  /// </summary>
  public int UploadConcurrency { get; set; } = 16;

  /// <summary>How long an idle worker waits for a notification before it looks for due jobs again.</summary>
  public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

  /// <summary>Attempts at one stage before the job fails.</summary>
  public int MaxAttempts { get; set; } = IngestionRetry.MaxAttempts;

  /// <summary>Settings of the Barcodes stage (ING-8).</summary>
  public BarcodeOptions Barcodes { get; set; } = new();

  /// <summary>Settings of the Ocr stage (ING-3).</summary>
  public OcrOptions Ocr { get; set; } = new();
}