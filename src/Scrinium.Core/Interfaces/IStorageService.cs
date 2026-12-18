using Scrinium.Core.Models;

namespace Scrinium.Core.Interfaces;

/// <summary>Blob storage.</summary>
public interface IStorageService
{
  /// <summary>Stores a blob under a new random key and returns the key.</summary>
  Task<string> UploadBlobAsync(Stream stream, string contentType, CancellationToken ct = default);

  /// <summary>Stores a blob under <paramref name="blobKey"/>, replacing any blob already there.</summary>
  Task PutBlobAsync(string blobKey, Stream stream, string contentType, CancellationToken ct = default);

  /// <summary>
  /// Opens a blob for reading without buffering it. Dispose the returned <see cref="StoredBlob.Content"/>
  /// when done; it holds the storage connection.
  /// </summary>
  /// <param name="blobKey">The blob's key.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <returns>The blob, or <c>null</c> when no blob has that key.</returns>
  /// <exception cref="HttpRequestException">The store answered with an error other than "not found".</exception>
  Task<StoredBlob?> OpenBlobAsync(string blobKey, CancellationToken ct = default);

  Task DeleteBlobAsync(string blobKey, CancellationToken ct = default);
  Task<bool> BlobExistsAsync(string blobKey, CancellationToken ct = default);
}