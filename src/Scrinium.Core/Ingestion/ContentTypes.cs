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

  /// <summary>The content types accepted for upload (see INGESTION.md).</summary>
  public static IReadOnlyList<string> AllowedUploadTypes { get; } = [Pdf, Jpeg, Png, Tiff];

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