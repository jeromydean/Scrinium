using Scrinium.Core.Models;

namespace Scrinium.Core.Ingestion;

/// <summary>The order of the ingestion stages. New stages are added here only.</summary>
public static class IngestionStages
{
  /// <summary>
  /// The stage a new job starts at: the job that stored the file processes it from the start (converting
  /// it first when <see cref="ContentTypes.NeedsConversion"/>); a job that reuses a stored file only
  /// attaches its sheets.
  /// </summary>
  /// <param name="ownsSourceFile">Whether the job stored the file.</param>
  /// <param name="contentType">The stored file's content type.</param>
  /// <exception cref="ArgumentNullException"><paramref name="contentType"/> is null.</exception>
  public static IngestionStage First(bool ownsSourceFile, string contentType)
  {
    ArgumentNullException.ThrowIfNull(contentType);
    if (!ownsSourceFile)
    {
      return IngestionStage.Attach;
    }

    return ContentTypes.NeedsConversion(contentType) ? IngestionStage.Convert : IngestionStage.Split;
  }

  /// <summary>
  /// The stage a retried job starts again at (API-2): the job that processes the file starts over, skipping
  /// Convert when the file already has its conversion; a job that waits for another upload's file only
  /// attaches its sheets.
  /// </summary>
  /// <param name="ownsSourceFile">Whether the job processes the file.</param>
  /// <param name="contentType">The stored file's content type.</param>
  /// <param name="hasConversion">Whether the file's PDF conversion is already stored.</param>
  /// <exception cref="ArgumentNullException"><paramref name="contentType"/> is null.</exception>
  public static IngestionStage Restart(bool ownsSourceFile, string contentType, bool hasConversion)
  {
    IngestionStage first = First(ownsSourceFile, contentType);
    return first == IngestionStage.Convert && hasConversion ? IngestionStage.Split : first;
  }

  /// <summary>The stage after <paramref name="stage"/>; <see cref="IngestionStage.Done"/> after the last.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="stage"/> is finished or unknown.</exception>
  public static IngestionStage Next(IngestionStage stage) => stage switch
  {
    IngestionStage.Convert => IngestionStage.Split,
    IngestionStage.Split => IngestionStage.Extract,
    IngestionStage.Extract => IngestionStage.Barcodes,
    IngestionStage.Barcodes => IngestionStage.Ocr,
    IngestionStage.Ocr => IngestionStage.Attach,
    IngestionStage.Attach => IngestionStage.Done,
    _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "A finished stage has no next stage."),
  };

  /// <summary><c>true</c> for <see cref="IngestionStage.Done"/> and <see cref="IngestionStage.Failed"/>.</summary>
  public static bool IsFinished(IngestionStage stage) => stage is IngestionStage.Done or IngestionStage.Failed;
}