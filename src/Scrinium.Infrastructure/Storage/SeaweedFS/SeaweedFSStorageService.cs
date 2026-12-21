using System.Net;
using System.Net.Http.Headers;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Storage.SeaweedFS;

/// <summary>Stores blobs through the SeaweedFS filer's HTTP API, under <c>/filer/files/&lt;key&gt;</c>.</summary>
/// <remarks>
/// Retries come from the client's resilience handler (<see cref="HttpResilience"/>). The upload of an
/// original (<see cref="UploadBlobAsync"/>) and any write whose stream can't be rewound are tried once.
/// </remarks>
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
    // Not retried (ARCH-3 decision 7): the upload request is the client's to retry; only the timeouts apply.
    await PutAsync(blobKey, stream, contentType, allowRetry: false, ct);
    return blobKey;
  }

  public Task PutBlobAsync(string blobKey, Stream stream, string contentType, CancellationToken ct = default) =>
    PutAsync(blobKey, stream, contentType, allowRetry: true, ct);

  private async Task PutAsync(string blobKey, Stream stream, string contentType, bool allowRetry, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(stream);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

    using (HttpRequestMessage request = new(HttpMethod.Put, BlobPath(blobKey)))
    {
      // StreamContent rewinds a seekable stream before each attempt; any other stream can be sent only once.
      if (!allowRetry || !stream.CanSeek)
      {
        HttpResilience.DisableRetry(request);
      }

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

  /// <inheritdoc />
  public async Task<StoredBlob?> OpenBlobAsync(string blobKey, CancellationToken ct = default)
  {
    string path = BlobPath(blobKey);

    // Headers only: the body is streamed to the reader, never buffered here.
    HttpResponseMessage response = await _httpClient.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
    try
    {
      if (response.StatusCode == HttpStatusCode.NotFound)
      {
        response.Dispose();
        return null;
      }

      response.EnsureSuccessStatusCode();

      Stream content = await response.Content.ReadAsStreamAsync(ct);
      HttpContentHeaders headers = response.Content.Headers;
      return new StoredBlob(new ResponseOwningStream(content, response), headers.ContentType?.ToString(), headers.ContentLength);
    }
    catch
    {
      // Nothing took ownership of the response; release the connection before rethrowing.
      response.Dispose();
      throw;
    }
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