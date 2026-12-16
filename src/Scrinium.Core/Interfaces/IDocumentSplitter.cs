using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Scrinium.Core.Interfaces;

public interface IDocumentSplitter
{
  /// <summary>
  /// Splits a document into its constituent pages and generates associated assets (thumbnails, previews, etc.).
  /// </summary>
  /// <param name="fileStream">The stream of the original document.</param>
  /// <param name="fileName">The name of the file.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>A collection of page asset information.</returns>
  Task<IEnumerable<PageAssets>> SplitDocumentAsync(Stream fileStream, string fileName, CancellationToken ct = default);
}

public record PageAssets(
    long SizeBytes,
    string Extension,
    Func<CancellationToken, Task<Stream>> GetHighResStreamAsync,
    Func<CancellationToken, Task<Stream>> GetPreviewStreamAsync,
    Func<CancellationToken, Task<Stream>> GetThumbnailStreamAsync
);