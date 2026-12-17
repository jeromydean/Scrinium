namespace Scrinium.Core.Interfaces;

/// <summary>Blob storage.</summary>
public interface IStorageService
{
  /// <summary>Stores a blob under a new random key and returns the key.</summary>
  Task<string> UploadBlobAsync(Stream stream, string contentType, CancellationToken ct = default);

  /// <summary>Stores a blob under <paramref name="blobKey"/>, replacing any blob already there.</summary>
  Task PutBlobAsync(string blobKey, Stream stream, string contentType, CancellationToken ct = default);

  Task<Stream> DownloadBlobAsync(string blobKey, CancellationToken ct = default);
  Task DeleteBlobAsync(string blobKey, CancellationToken ct = default);
  Task<bool> BlobExistsAsync(string blobKey, CancellationToken ct = default);
}