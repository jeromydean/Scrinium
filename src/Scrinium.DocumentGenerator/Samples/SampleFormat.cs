namespace Scrinium.DocumentGenerator.Samples;

/// <summary>The file format of a sample document.</summary>
public enum SampleFormat
{
  /// <summary>PDF: a text PDF, or an image-only scan when the document is scanned.</summary>
  Pdf,

  /// <summary>Word processing (OOXML).</summary>
  Docx,

  /// <summary>Spreadsheet (OOXML).</summary>
  Xlsx,

  /// <summary>Presentation (OOXML).</summary>
  Pptx,

  /// <summary>Word processing (OpenDocument).</summary>
  Odt,

  /// <summary>Spreadsheet (OpenDocument).</summary>
  Ods,

  /// <summary>Presentation (OpenDocument).</summary>
  Odp,

  /// <summary>Rich text.</summary>
  Rtf,

  /// <summary>Plain text, UTF-8 with a byte order mark.</summary>
  Txt,

  /// <summary>A scan as a multi-page 1-bit TIFF (CCITT G4).</summary>
  Tiff,

  /// <summary>A scan as one grayscale JPEG.</summary>
  Jpeg,

  /// <summary>A scan as one grayscale PNG.</summary>
  Png,
}