namespace Scrinium.Core.Ingestion;

/// <summary>MIME type constants and helpers for ingested files.</summary>
public static class ContentTypes
{
  /// <summary>PDF documents.</summary>
  public const string Pdf = "application/pdf";

  /// <summary>JPEG images.</summary>
  public const string Jpeg = "image/jpeg";

  /// <summary>PNG images.</summary>
  public const string Png = "image/png";

  /// <summary>TIFF images.</summary>
  public const string Tiff = "image/tiff";

  /// <summary>Fallback for unknown binary content.</summary>
  public const string OctetStream = "application/octet-stream";

  /// <summary>Legacy Word documents (DOC).</summary>
  public const string Doc = "application/msword";

  /// <summary>Word documents (DOCX).</summary>
  public const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

  /// <summary>Rich Text Format (RTF).</summary>
  public const string Rtf = "application/rtf";

  /// <summary>OpenDocument text (ODT).</summary>
  public const string Odt = "application/vnd.oasis.opendocument.text";

  /// <summary>Plain text (TXT).</summary>
  public const string PlainText = "text/plain";

  /// <summary>Legacy Excel workbooks (XLS).</summary>
  public const string Xls = "application/vnd.ms-excel";

  /// <summary>Excel workbooks (XLSX).</summary>
  public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

  /// <summary>OpenDocument spreadsheets (ODS).</summary>
  public const string Ods = "application/vnd.oasis.opendocument.spreadsheet";

  /// <summary>Legacy PowerPoint presentations (PPT).</summary>
  public const string Ppt = "application/vnd.ms-powerpoint";

  /// <summary>PowerPoint presentations (PPTX).</summary>
  public const string Pptx = "application/vnd.openxmlformats-officedocument.presentationml.presentation";

  /// <summary>OpenDocument presentations (ODP).</summary>
  public const string Odp = "application/vnd.oasis.opendocument.presentation";

  // The formats stored with a PDF conversion (CONV-1), with the extension that tells the converter
  // the format. One table: every other list of these formats follows it.
  private static readonly Dictionary<string, string> ConversionExtensions = new(StringComparer.OrdinalIgnoreCase)
  {
    [Doc] = ".doc",
    [Docx] = ".docx",
    [Rtf] = ".rtf",
    [Odt] = ".odt",
    [PlainText] = ".txt",
    [Xls] = ".xls",
    [Xlsx] = ".xlsx",
    [Ods] = ".ods",
    [Ppt] = ".ppt",
    [Pptx] = ".pptx",
    [Odp] = ".odp",
  };

  /// <summary>The content types accepted for upload (see INGESTION.md).</summary>
  public static IReadOnlyList<string> AllowedUploadTypes { get; } = [Pdf, Jpeg, Png, Tiff];

  /// <summary>
  /// The content types that are stored with a PDF conversion that sheets point at (CONV-1). Not accepted
  /// for upload yet (CONV-1c).
  /// </summary>
  public static IReadOnlyList<string> ConvertibleTypes { get; } = [.. ConversionExtensions.Keys];

  /// <summary>
  /// <c>true</c> when a stored file of this type has no fixed pages and is converted to PDF before it is
  /// split (DOCX, XLSX, TXT, …); <c>false</c> for PDF, the image types and anything unknown.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="contentType"/> is null.</exception>
  public static bool NeedsConversion(string contentType)
  {
    ArgumentNullException.ThrowIfNull(contentType);
    return ConversionExtensions.ContainsKey(contentType);
  }

  /// <summary>
  /// The canonical extension of a type that needs conversion, with its dot (e.g. <c>.docx</c>). The
  /// converter picks its import filter by extension, so it gets this, never the uploader's file name.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="contentType"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="contentType"/> does not need conversion.</exception>
  public static string ConversionExtension(string contentType)
  {
    ArgumentNullException.ThrowIfNull(contentType);
    return ConversionExtensions.TryGetValue(contentType, out string? extension)
      ? extension
      : throw new ArgumentException($"Files of type {contentType} are not converted.", nameof(contentType));
  }

  /// <summary>Maps a file extension (with or without the leading dot) to a MIME type.</summary>
  /// <param name="extension">The extension, e.g. <c>.pdf</c>.</param>
  /// <returns>The MIME type, or <see cref="OctetStream"/> when unknown.</returns>
  public static string FromExtension(string? extension)
  {
    if (string.IsNullOrWhiteSpace(extension))
    {
      return OctetStream;
    }

    string normalized = extension.Trim().TrimStart('.').ToUpperInvariant();
    return normalized switch
    {
      "PDF" => Pdf,
      "JPG" or "JPEG" => Jpeg,
      "PNG" => Png,
      "TIF" or "TIFF" => Tiff,
      _ => OctetStream,
    };
  }
}