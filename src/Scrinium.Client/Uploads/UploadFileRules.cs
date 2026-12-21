namespace Scrinium.Client.Uploads;

/// <summary>
/// Checks a file before it is uploaded, so the user hears about a wrong type or size without a round
/// trip. The server checks again, including the file's signature.
/// </summary>
public static class UploadFileRules
{
  /// <summary>The largest file the API accepts; the same limit as the server's <c>UploadValidator</c>.</summary>
  public const long MaxFileSizeBytes = 50L * 1024 * 1024;

  /// <summary>Shown for a file whose extension is not one the API accepts.</summary>
  public const string WrongTypeMessage = "Scrinium accepts PDF, JPEG, PNG, TIFF, DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP files.";

  /// <summary>Shown for a macro-enabled Office file (DOCM, XLSM, PPTM and their variants).</summary>
  public const string MacroEnabledMessage = "Macro-enabled Office files (DOCM, XLSM, PPTM) are not accepted. Save the file without macros and upload it again.";

  /// <summary>Shown for a file with no bytes.</summary>
  public const string EmptyMessage = "The file is empty.";

  /// <summary>Shown for a file over <see cref="MaxFileSizeBytes"/>.</summary>
  public const string TooLargeMessage = "The file is larger than 50 MB.";

  private static readonly string[] MacroEnabledExtensions = [".docm", ".dotm", ".xlsm", ".xltm", ".pptm", ".potm", ".ppsm"];

  private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
  {
    [".pdf"] = "application/pdf",
    [".jpg"] = "image/jpeg",
    [".jpeg"] = "image/jpeg",
    [".png"] = "image/png",
    [".tif"] = "image/tiff",
    [".tiff"] = "image/tiff",
    [".doc"] = "application/msword",
    [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    [".rtf"] = "application/rtf",
    [".odt"] = "application/vnd.oasis.opendocument.text",
    [".txt"] = "text/plain",
    [".xls"] = "application/vnd.ms-excel",
    [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    [".ods"] = "application/vnd.oasis.opendocument.spreadsheet",
    [".ppt"] = "application/vnd.ms-powerpoint",
    [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    [".odp"] = "application/vnd.oasis.opendocument.presentation",
  };

  /// <summary>Returns the content type for the file's extension, or the reason it can't be uploaded.</summary>
  /// <param name="fileName">The file's name, e.g. <c>Invoice.PDF</c>.</param>
  /// <param name="length">The file's size in bytes.</param>
  public static UploadFileCheck Check(string fileName, long length)
  {
    ArgumentNullException.ThrowIfNull(fileName);

    string extension = Path.GetExtension(fileName);
    if (MacroEnabledExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
    {
      return UploadFileCheck.Refused(MacroEnabledMessage);
    }

    if (!ContentTypes.TryGetValue(extension, out string? contentType))
    {
      return UploadFileCheck.Refused(WrongTypeMessage);
    }

    if (length <= 0)
    {
      return UploadFileCheck.Refused(EmptyMessage);
    }

    if (length > MaxFileSizeBytes)
    {
      return UploadFileCheck.Refused(TooLargeMessage);
    }

    return UploadFileCheck.Allowed(contentType);
  }
}