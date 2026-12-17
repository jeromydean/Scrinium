using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Ingests uploaded documents into storage, the database and the outbox.</summary>
public interface IDocumentIngestionService
{
  /// <summary>
  /// Ingests a document. With no <paramref name="bundleId"/>, its first page becomes a new root sheet
  /// and the rest its children; otherwise every page is appended to that bundle as a child.
  /// </summary>
  /// <param name="fileStream">The file content.</param>
  /// <param name="fileName">The original file name.</param>
  /// <param name="contentType">The validated MIME type of the file.</param>
  /// <param name="bundleId">The root sheet of an existing bundle to append to, or <c>null</c> to start a new bundle.</param>
  /// <param name="tokens">The caller's access tokens. Must not be empty.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The id of the bundle (its root sheet) the document was added to.</returns>
  /// <exception cref="ArgumentException">No tokens, the file is too large, or <paramref name="bundleId"/> is not a root sheet.</exception>
  /// <exception cref="KeyNotFoundException"><paramref name="bundleId"/> does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">The caller has no access to <paramref name="bundleId"/>.</exception>
  /// <exception cref="InvalidOperationException">The splitter found no pages.</exception>
  Task<Identity> IngestDocumentAsync(Stream fileStream, string fileName, string contentType, Identity? bundleId, IEnumerable<string> tokens, CancellationToken ct = default);
}