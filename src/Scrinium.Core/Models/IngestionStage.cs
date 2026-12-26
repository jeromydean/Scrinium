namespace Scrinium.Core.Models;

/// <summary>
/// The step an <see cref="IngestionJob"/> runs next. The order lives in <see cref="Ingestion.IngestionStages"/>.
/// Stored as its name, so new stages can be added between the existing ones.
/// </summary>
public enum IngestionStage
{
  /// <summary>Convert a file without fixed pages (DOCX, XLSX, TXT, …) to a PDF conversion (CONV-1).</summary>
  Convert,

  /// <summary>Count the pages, store each page's renditions and text.</summary>
  Split,

  /// <summary>Extract the file's metadata and the text layer of each page (ING-5).</summary>
  Extract,

  /// <summary>Read the barcodes on the pages (ING-8).</summary>
  Barcodes,

  /// <summary>Read the pages without a usable text layer by OCR, then mark the file ready (ING-3).</summary>
  Ocr,

  /// <summary>Make the sheets in the bundle and write their index events.</summary>
  Attach,

  /// <summary>Finished: the upload's sheets exist.</summary>
  Done,

  /// <summary>Gave up: see the job's error.</summary>
  Failed,
}