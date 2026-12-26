using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Core.Uploads;

/// <summary>
/// The stage chips of an upload row (API-2, decided with the user 2026-12-22): Received · Convert (only for
/// files that need conversion) · Split · Text · Barcodes · OCR · Attach · Indexed. They follow the pipeline's real
/// stages (<see cref="IngestionStages"/>); Indexed comes from the search index's backlog (<see cref="IndexStatus"/>).
/// </summary>
public static class UploadStageChips
{
  /// <summary>The upload arrived and its file is stored.</summary>
  public const string Received = "Received";

  /// <summary><see cref="IngestionStage.Convert"/>.</summary>
  public const string Convert = "Convert";

  /// <summary><see cref="IngestionStage.Split"/>: pages, thumbnails and page PDFs.</summary>
  public const string Split = "Split";

  /// <summary><see cref="IngestionStage.Extract"/>: metadata and text layers.</summary>
  public const string Text = "Text";

  /// <summary><see cref="IngestionStage.Barcodes"/> (ING-8).</summary>
  public const string Barcodes = "Barcodes";

  /// <summary><see cref="IngestionStage.Ocr"/>.</summary>
  public const string Ocr = "OCR";

  /// <summary><see cref="IngestionStage.Attach"/>: the sheets join the bundle.</summary>
  public const string Attach = "Attach";

  /// <summary>The sheets have reached the search index.</summary>
  public const string Indexed = "Indexed";

  /// <summary>Returns the chips of <paramref name="job"/>.</summary>
  /// <param name="job">The upload's job.</param>
  /// <param name="contentType">The uploaded file's content type: decides whether a Convert chip is shown.</param>
  /// <param name="indexed">Whether the finished upload has reached the search index (<see cref="IndexStatus.IsIndexed"/>).</param>
  /// <exception cref="ArgumentNullException"><paramref name="job"/> or <paramref name="contentType"/> is null.</exception>
  public static IReadOnlyList<UploadStageChip> For(IngestionJob job, string contentType, bool indexed)
  {
    ArgumentNullException.ThrowIfNull(job);
    return For(job.Stage, job.FailedStage, job.OwnsSourceFile, contentType, indexed);
  }

  /// <summary>Returns the chips of an upload at <paramref name="stage"/>.</summary>
  /// <param name="stage">The job's stage.</param>
  /// <param name="failedStage">For a failed job, the stage it failed at.</param>
  /// <param name="ownsSourceFile">Whether the job processes its file (otherwise it reuses an earlier upload's).</param>
  /// <param name="contentType">The uploaded file's content type: decides whether a Convert chip is shown.</param>
  /// <param name="indexed">Whether the finished upload has reached the search index (<see cref="IndexStatus.IsIndexed"/>).</param>
  /// <exception cref="ArgumentNullException"><paramref name="contentType"/> is null.</exception>
  public static IReadOnlyList<UploadStageChip> For(IngestionStage stage, IngestionStage? failedStage, bool ownsSourceFile, string contentType, bool indexed)
  {
    ArgumentNullException.ThrowIfNull(contentType);

    List<IngestionStage> stages = [IngestionStage.Split, IngestionStage.Extract, IngestionStage.Barcodes, IngestionStage.Ocr, IngestionStage.Attach];
    if (ContentTypes.NeedsConversion(contentType))
    {
      stages.Insert(0, IngestionStage.Convert);
    }

    // The stage the job is at (or failed at); Done is past every stage.
    bool failed = stage == IngestionStage.Failed;
    IngestionStage current = failed ? failedStage ?? IngestionStage.Attach : stage;
    int currentIndex = current == IngestionStage.Done ? stages.Count : stages.IndexOf(current);

    List<UploadStageChip> chips = new(stages.Count + 2) { new(Received, UploadStageState.Done) };
    for (int i = 0; i < stages.Count; i++)
    {
      chips.Add(new UploadStageChip(NameOf(stages[i]), StateAt(ownsSourceFile, stages[i], i, currentIndex, failed)));
    }

    UploadStageState indexedState = stage == IngestionStage.Done
      ? indexed ? UploadStageState.Done : UploadStageState.Active
      : UploadStageState.Pending;
    chips.Add(new UploadStageChip(Indexed, indexedState));
    return chips;
  }

  /// <summary>The chip name of a processing stage.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="stage"/> is finished.</exception>
  public static string NameOf(IngestionStage stage) => stage switch
  {
    IngestionStage.Convert => Convert,
    IngestionStage.Split => Split,
    IngestionStage.Extract => Text,
    IngestionStage.Barcodes => Barcodes,
    IngestionStage.Ocr => Ocr,
    IngestionStage.Attach => Attach,
    _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "A finished stage has no chip."),
  };

  private static UploadStageState StateAt(bool ownsSourceFile, IngestionStage stage, int index, int currentIndex, bool failed)
  {
    if (!ownsSourceFile && stage != IngestionStage.Attach)
    {
      // A job that reuses a stored file only attaches; the file's own upload ran the other stages.
      return UploadStageState.Skipped;
    }

    if (index < currentIndex)
    {
      return UploadStageState.Done;
    }

    if (index == currentIndex)
    {
      return failed ? UploadStageState.Failed : UploadStageState.Active;
    }

    return UploadStageState.Pending;
  }
}