using Scrinium.Core.Models;

namespace Scrinium.Core.Interfaces;

/// <summary>Blob storage. Callers choose the keys, so storing a blob again under its key is safe.</summary>
public interface IStorageService
{
  /// <summary>
  /// Stores a blob under <paramref name="blobKey"/>, replacing any blob already there. The whole stream is stored,
  /// from position 0 whatever its current position, and left open.
  /// </summary>
  /// <param name="blobKey">The blob's key.</param>
  /// <param name="stream">The content. It must be seekable: its length is sent first, and a retry reads it again.</param>
  /// <param name="contentType">The content type to keep with the blob.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="blobKey"/> or <paramref name="contentType"/> is blank, the key is too long, or <paramref name="stream"/> can't seek.</exception>
  /// <exception cref="HttpRequestException">The store failed or could not be reached.</exception>
  Task PutBlobAsync(string blobKey, Stream stream, string contentType, CancellationToken ct = default);

  /// <summary>
  /// Opens a blob for reading without buffering it. Dispose the returned <see cref="StoredBlob.Content"/>
  /// when done; it holds the storage connection.
  /// </summary>
  /// <param name="blobKey">The blob's key.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <returns>The blob, or <c>null</c> only when no blob has that key.</returns>
  /// <exception cref="ArgumentException"><paramref name="blobKey"/> is blank or too long.</exception>
  /// <exception cref="HttpRequestException">The store failed (a missing bucket or refused credentials included) or could not be reached.</exception>
  Task<StoredBlob?> OpenBlobAsync(string blobKey, CancellationToken ct = default);

  /// <summary>Deletes a blob. A key no blob has is not an error.</summary>
  /// <param name="blobKey">The blob's key.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <exception cref="ArgumentException"><paramref name="blobKey"/> is blank or too long.</exception>
  /// <exception cref="HttpRequestException">The store failed or could not be reached.</exception>
  Task DeleteBlobAsync(string blobKey, CancellationToken ct = default);
}