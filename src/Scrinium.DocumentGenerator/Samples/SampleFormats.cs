using Scrinium.Core.Ingestion;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>The file name extension and declared content type of each <see cref="SampleFormat"/>.</summary>
public static class SampleFormats
{
  /// <summary>Every format, in enum order.</summary>
  public static IReadOnlyList<SampleFormat> All { get; } = Enum.GetValues<SampleFormat>();

  /// <summary>The file name extension, without the dot.</summary>
  public static string Extension(SampleFormat format) => format switch
  {
    SampleFormat.Pdf => "pdf",
    SampleFormat.Docx => "docx",
    SampleFormat.Xlsx => "xlsx",
    SampleFormat.Pptx => "pptx",
    SampleFormat.Odt => "odt",
    SampleFormat.Ods => "ods",
    SampleFormat.Odp => "odp",
    SampleFormat.Rtf => "rtf",
    SampleFormat.Txt => "txt",
    SampleFormat.Tiff => "tif",
    SampleFormat.Jpeg => "jpg",
    SampleFormat.Png => "png",
    _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown format."),
  };

  /// <summary>The content type the upload declares (from <see cref="ContentTypes"/>).</summary>
  public static string ContentType(SampleFormat format) => format switch
  {
    SampleFormat.Pdf => ContentTypes.Pdf,
    SampleFormat.Docx => ContentTypes.Docx,
    SampleFormat.Xlsx => ContentTypes.Xlsx,
    SampleFormat.Pptx => ContentTypes.Pptx,
    SampleFormat.Odt => ContentTypes.Odt,
    SampleFormat.Ods => ContentTypes.Ods,
    SampleFormat.Odp => ContentTypes.Odp,
    SampleFormat.Rtf => ContentTypes.Rtf,
    SampleFormat.Txt => ContentTypes.PlainText,
    SampleFormat.Tiff => ContentTypes.Tiff,
    SampleFormat.Jpeg => ContentTypes.Jpeg,
    SampleFormat.Png => ContentTypes.Png,
    _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown format."),
  };

  /// <summary>Whether the format is always a scan (an image with no text layer).</summary>
  public static bool IsImage(SampleFormat format) => format is SampleFormat.Tiff or SampleFormat.Jpeg or SampleFormat.Png;

  /// <summary>Whether the format can carry document properties (a PDF's <c>/Info</c> or an Office file's core properties).</summary>
  public static bool CanCarryInfo(SampleFormat format) =>
    format is SampleFormat.Pdf or SampleFormat.Docx or SampleFormat.Xlsx or SampleFormat.Pptx or SampleFormat.Odt or SampleFormat.Ods or SampleFormat.Odp;

  /// <summary>Whether the format holds tables (each line's tab-separated parts become cells).</summary>
  public static bool IsSpreadsheet(SampleFormat format) => format is SampleFormat.Xlsx or SampleFormat.Ods;

  /// <summary>Whether the format holds slides.</summary>
  public static bool IsPresentation(SampleFormat format) => format is SampleFormat.Pptx or SampleFormat.Odp;
}