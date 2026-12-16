using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Ingests uploaded documents into storage, the database and the outbox.</summary>
public interface IDocumentIngestionService
{
  /// <summary>Ingests a document.</summary>
  /// <param name="fileStream">The file content.</param>
  /// <param name="fileName">The original file name.</param>
  /// <param name="bundleId">An existing bundle to append to, or <c>null</c> to create a new bundle.</param>
  /// <param name="tokens">The caller's access tokens. Must not be empty.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The id of the bundle the document was added to.</returns>
  /// <exception cref="ArgumentException">No tokens, or the file is too large.</exception>
  /// <exception cref="KeyNotFoundException"><paramref name="bundleId"/> does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">The caller has no access to <paramref name="bundleId"/>.</exception>
  Task<Identity> IngestDocumentAsync(Stream fileStream, string fileName, Identity? bundleId, IEnumerable<string> tokens, CancellationToken ct = default);
}