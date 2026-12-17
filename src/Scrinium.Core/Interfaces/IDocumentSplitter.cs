namespace Scrinium.Core.Interfaces;

/// <summary>Finds the pages of a source file and renders each one (images plus a single-page PDF viewing copy).</summary>
public interface IDocumentSplitter
{
  /// <summary>
  /// Returns one entry per page or frame, in order: entry <c>i</c> is source index <c>i</c>.
  /// The file itself is stored once; pages are never cut out into files of their own.
  /// </summary>
  /// <param name="fileStream">The source file.</param>
  /// <param name="fileName">The name of the file.</param>
  /// <param name="ct">Cancellation token.</param>
  Task<IReadOnlyList<PageRenditions>> SplitDocumentAsync(Stream fileStream, string fileName, CancellationToken ct = default);
}