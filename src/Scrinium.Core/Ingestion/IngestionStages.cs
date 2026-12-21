using Scrinium.Core.Models;

namespace Scrinium.Core.Ingestion;

/// <summary>The order of the ingestion stages. New stages (Convert, Ocr) are added here only.</summary>
public static class IngestionStages
{
  /// <summary>
  /// The stage a new job starts at: the job that stored the file processes it from the start; a job
  /// that reuses a stored file only attaches its sheets.
  /// </summary>
  public static IngestionStage First(bool ownsSourceFile) => ownsSourceFile ? IngestionStage.Split : IngestionStage.Attach;

  /// <summary>The stage after <paramref name="stage"/>; <see cref="IngestionStage.Done"/> after the last.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="stage"/> is finished or unknown.</exception>
  public static IngestionStage Next(IngestionStage stage) => stage switch
  {
    IngestionStage.Split => IngestionStage.Extract,
    IngestionStage.Extract => IngestionStage.Attach,
    IngestionStage.Attach => IngestionStage.Done,
    _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "A finished stage has no next stage."),
  };

  /// <summary><c>true</c> for <see cref="IngestionStage.Done"/> and <see cref="IngestionStage.Failed"/>.</summary>
  public static bool IsFinished(IngestionStage stage) => stage is IngestionStage.Done or IngestionStage.Failed;
}