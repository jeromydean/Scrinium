using System.Net;
using System.Net.Http.Headers;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Storage.SeaweedFS;

/// <summary>Stores blobs through the SeaweedFS filer's HTTP API, under <c>/filer/files/&lt;key&gt;</c>.</summary>
public sealed class SeaweedFSStorageService : IStorageService
{
  private const string FilesPath = "/filer/files/";

  private readonly HttpClient _httpClient;

  public SeaweedFSStorageService(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  public async Task<string> UploadBlobAsync(Stream stream, string contentType, CancellationToken ct = default)
  {
    string blobKey = Guid.NewGuid().ToString();
    await PutBlobAsync(blobKey, stream, contentType, ct);
    return blobKey;
  }

  public async Task PutBlobAsync(string blobKey, Stream stream, string contentType, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(stream);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

    using (HttpRequestMessage request = new(HttpMethod.Put, BlobPath(blobKey)))
    {
      request.Content = new StreamContent(stream);
      request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);

      try
      {
        using (HttpResponseMessage response = await _httpClient.SendAsync(request, ct))
        {
          response.EnsureSuccessStatusCode();
        }
      }
      finally
      {
        // The caller owns the stream. Disposing the request would dispose its StreamContent and,
        // with it, the stream; detach the content so the caller can rewind and read it again.
        request.Content = null;
      }
    }
  }

  public async Task<Stream> DownloadBlobAsync(string blobKey, CancellationToken ct = default)
  {
    HttpResponseMessage response = await _httpClient.GetAsync(BlobPath(blobKey), HttpCompletionOption.ResponseHeadersRead, ct);
    response.EnsureSuccessStatusCode();

    return await response.Content.ReadAsStreamAsync(ct);
  }

  public async Task DeleteBlobAsync(string blobKey, CancellationToken ct = default)
  {
    using (HttpResponseMessage response = await _httpClient.DeleteAsync(BlobPath(blobKey), ct))
    {
      response.EnsureSuccessStatusCode();
    }
  }

  public async Task<bool> BlobExistsAsync(string blobKey, CancellationToken ct = default)
  {
    using (HttpRequestMessage request = new(HttpMethod.Head, BlobPath(blobKey)))
    using (HttpResponseMessage response = await _httpClient.SendAsync(request, ct))
    {
      return response.StatusCode == HttpStatusCode.OK;
    }
  }

  private static string BlobPath(string blobKey)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(blobKey);
    return FilesPath + Uri.EscapeDataString(blobKey);
  }
}