using System.Threading;
using System.IO;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

public interface IStorageService
{
  Task<string> UploadBlobAsync(Stream stream, string contentType, CancellationToken ct = default);
  Task<Stream> DownloadBlobAsync(string blobKey, CancellationToken ct = default);
  Task DeleteBlobAsync(string blobKey, CancellationToken ct = default);
  Task<bool> BlobExistsAsync(string blobKey, CancellationToken ct = default);
}
