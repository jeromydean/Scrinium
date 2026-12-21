namespace Scrinium.Core.Ingestion;

/// <summary>Limits of the conversion of Office and text files to PDF (CONV-1).</summary>
public static class ConversionLimits
{
  /// <summary>The largest PDF a conversion may produce, in bytes (200 MB).</summary>
  public const long MaxOutputBytes = 200L * 1024 * 1024;

  /// <summary>The message when a conversion exceeds <see cref="MaxOutputBytes"/>.</summary>
  public const string OutputTooLargeMessage = "The converted document is too large.";

  /// <summary>The message when the file is password-protected.</summary>
  public const string PasswordProtectedMessage = "Password-protected files are not accepted. Remove the password and upload the file again.";

  /// <summary>The message for a TXT file that isn't valid UTF-8 or UTF-16 with a byte order mark (CONV-1c).</summary>
  public const string TextEncodingMessage = "Text files must be UTF-8 or UTF-16 with a byte order mark.";

  /// <summary>The most entries a ZIP-based (OOXML or ODF) package may hold (CONV-1c, a zip-bomb guard).</summary>
  public const int MaxZipEntries = 10_000;

  /// <summary>
  /// The largest declared uncompressed size of a part the inspector reads (<c>[Content_Types].xml</c>,
  /// <c>mimetype</c>, <c>manifest.xml</c>), in bytes (10 MB, CONV-1c, a zip-bomb guard).
  /// </summary>
  public const long MaxZipPartBytes = 10L * 1024 * 1024;

  /// <summary>
  /// The largest total declared uncompressed size of a ZIP-based package, in bytes (1 GB, CONV-1c, a
  /// zip-bomb guard).
  /// </summary>
  public const long MaxZipTotalUncompressedBytes = 1024L * 1024 * 1024;

  /// <summary>The message when a ZIP-based package is damaged or exceeds a zip-bomb guard (CONV-1c).</summary>
  public const string DamagedOrTooLargeMessage = "The file is damaged or too large to convert.";

  /// <summary>The message when the file's main part is missing or the archive can't be read (CONV-1c).</summary>
  /// <param name="displayName">The declared type's display name, e.g. <c>DOCX</c>.</param>
  public static string DamagedOrNotAMessage(string displayName) => $"The file is damaged or is not a {displayName} file.";

  /// <summary>The message when the archive is a different format's package than declared (CONV-1c).</summary>
  /// <param name="displayName">The declared type's display name, e.g. <c>DOCX</c>.</param>
  public static string WrongFamilyMessage(string displayName) => $"The file's content is not a {displayName} file.";
}