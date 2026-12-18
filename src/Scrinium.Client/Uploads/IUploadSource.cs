namespace Scrinium.Client.Uploads;

/// <summary>A file to upload, wherever it comes from (a file picker, a drop, a test).</summary>
public interface IUploadSource
{
  /// <summary>The file's name, e.g. <c>Invoice.pdf</c>.</summary>
  string Name { get; }

  /// <summary>The file's size in bytes; 0 when unknown.</summary>
  long Length { get; }

  /// <summary>Opens the file for reading. The caller disposes the stream.</summary>
  /// <exception cref="IOException">The file can't be read.</exception>
  /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
  Task<Stream> OpenReadAsync(CancellationToken ct = default);
}