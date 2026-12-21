namespace Scrinium.Core.Models;

/// <summary>
/// The step an <see cref="IngestionJob"/> runs next. The order lives in <see cref="Ingestion.IngestionStages"/>.
/// Stored as its name, so new stages (Convert, Ocr) can be added between the existing ones.
/// </summary>
public enum IngestionStage
{
  /// <summary>Count the pages, store each page's renditions and text.</summary>
  Split,

  /// <summary>Extract the file's metadata.</summary>
  Extract,

  /// <summary>Make the sheets in the bundle and write their index events.</summary>
  Attach,

  /// <summary>Finished: the upload's sheets exist.</summary>
  Done,

  /// <summary>Gave up: see the job's error.</summary>
  Failed,
}