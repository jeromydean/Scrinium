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
}