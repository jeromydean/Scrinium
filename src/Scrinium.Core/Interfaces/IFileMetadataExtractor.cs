using Scrinium.Core.Models;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads the embedded metadata (title, author, dates, …) of a source file.</summary>
public interface IFileMetadataExtractor
{
  /// <summary>
  /// Returns the file's metadata pairs in the order the format holds them. The output is raw:
  /// ingestion applies <c>FileMetadataPolicy</c> before storing it.
  /// </summary>
  /// <param name="fileStream">The source file.</param>
  /// <param name="fileName">The name of the file.</param>
  /// <param name="contentType">The MIME type of the file.</param>
  /// <param name="ct">Cancellation token.</param>
  Task<IReadOnlyList<MetadataEntry>> ExtractAsync(Stream fileStream, string fileName, string contentType, CancellationToken ct = default);
}