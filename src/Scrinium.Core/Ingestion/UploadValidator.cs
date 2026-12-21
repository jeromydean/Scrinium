namespace Scrinium.Core.Ingestion;

/// <summary>Validates an uploaded file against the rules in INGESTION.md.</summary>
public static class UploadValidator
{
  /// <summary>The maximum accepted upload size (50 MB).</summary>
  public const long MaxFileSizeBytes = 50L * 1024 * 1024;

  /// <summary>The message for a macro-enabled Office file (DOCM, XLSM, PPTM and their variants).</summary>
  public const string MacroEnabledMessage = "Macro-enabled Office files (DOCM, XLSM, PPTM) are not accepted. Save the file without macros and upload it again.";

  private static readonly string[] MacroEnabledExtensions = [".docm", ".dotm", ".xlsm", ".xltm", ".pptm", ".potm", ".ppsm"];

  /// <summary>Validates size, declared content type, the file name's extension and the file signature.</summary>
  /// <param name="length">The file length in bytes.</param>
  /// <param name="contentType">The content type declared by the client.</param>
  /// <param name="fileName">
  /// The uploaded file's name. Only checked for the formats added by CONV-1c, whose extension must match
  /// the declared type; the original four types accept any name, as before.
  /// </param>
  /// <param name="header">The first bytes of the file (see <see cref="FileSignature.HeaderLength"/>).</param>
  /// <returns>An error message, or <c>null</c> when the file is valid.</returns>
  public static string? Validate(long length, string? contentType, string? fileName, ReadOnlySpan<byte> header)
  {
    if (length <= 0)
    {
      return "No file uploaded or file is empty.";
    }

    if (length > MaxFileSizeBytes)
    {
      return "File size exceeds the limit of 50MB.";
    }

    string extension = Path.GetExtension(fileName ?? string.Empty);
    if (MacroEnabledExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
    {
      return MacroEnabledMessage;
    }

    string normalizedType = ContentTypes.Normalize(contentType);
    bool needsConversion = ContentTypes.NeedsConversion(normalizedType);
    if (!needsConversion && !ContentTypes.AllowedUploadTypes.Contains(normalizedType))
    {
      return $"Invalid file type: {contentType}. Allowed types are: {string.Join(", ", ContentTypes.AllAcceptedDisplayNames)}";
    }

    if (needsConversion && !string.Equals(extension, ContentTypes.ConversionExtension(normalizedType), StringComparison.OrdinalIgnoreCase))
    {
      return $"The file name's extension does not match its type {ContentTypes.DisplayName(normalizedType)}.";
    }

    if (!FileSignature.Matches(header, normalizedType))
    {
      return $"File content does not match the declared type {normalizedType}.";
    }

    return null;
  }
}