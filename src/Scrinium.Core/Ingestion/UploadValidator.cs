namespace Scrinium.Core.Ingestion;

/// <summary>Validates an uploaded file against the rules in INGESTION.md.</summary>
public static class UploadValidator
{
  /// <summary>The maximum accepted upload size (50 MB).</summary>
  public const long MaxFileSizeBytes = 50L * 1024 * 1024;

  /// <summary>Validates size, declared content type and file signature.</summary>
  /// <param name="length">The file length in bytes.</param>
  /// <param name="contentType">The content type declared by the client.</param>
  /// <param name="header">The first bytes of the file (see <see cref="FileSignature.HeaderLength"/>).</param>
  /// <returns>An error message, or <c>null</c> when the file is valid.</returns>
  public static string? Validate(long length, string? contentType, ReadOnlySpan<byte> header)
  {
    if (length <= 0)
    {
      return "No file uploaded or file is empty.";
    }

    if (length > MaxFileSizeBytes)
    {
      return "File size exceeds the limit of 50MB.";
    }

    string normalizedType = contentType?.Trim().ToLowerInvariant() ?? string.Empty;
    if (!ContentTypes.AllowedUploadTypes.Contains(normalizedType))
    {
      return $"Invalid file type: {contentType}. Allowed types are: {string.Join(", ", ContentTypes.AllowedUploadTypes)}";
    }

    if (!FileSignature.Matches(header, normalizedType))
    {
      return $"File content does not match the declared type {normalizedType}.";
    }

    return null;
  }
}