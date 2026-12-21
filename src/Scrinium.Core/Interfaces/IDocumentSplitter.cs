using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Interfaces;

/// <summary>Finds the pages of a source file and renders the requested renditions of them.</summary>
public interface IDocumentSplitter
{
  /// <summary>
  /// Counts the file's pages or frames and renders what <paramref name="request"/> asks for. The file
  /// itself is stored once; renditions are a cache of it, keyed by page (<see cref="RenditionKeys"/>).
  /// </summary>
  /// <param name="fileStream">The source file.</param>
  /// <param name="fileName">The name of the file.</param>
  /// <param name="request">The pages and kinds to render.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The page count and renditions. Dispose it once the renditions are stored.</returns>
  /// <exception cref="IngestionRejectedException">The file can't be rendered and trying again won't help.</exception>
  Task<RenderedPages> RenderAsync(Stream fileStream, string fileName, RenderRequest request, CancellationToken ct = default);
}