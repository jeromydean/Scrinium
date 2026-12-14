using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Storage.SeaweedFS;

public class SeaweedFSStorageService : IStorageService
{
  private readonly HttpClient _httpClient;
  private readonly string _baseUrl;

  public SeaweedFSStorageService(HttpClient httpClient, string baseUrl)
  {
    _httpClient = httpClient;
    _baseUrl = baseUrl.TrimEnd('/');
  }

  public async Task<string> UploadBlobAsync(Stream stream, string contentType, CancellationToken ct = default)
  {
    string blobKey = Guid.NewGuid().ToString();
    string url = $"{_baseUrl}/filer/files/{blobKey}";
    
    using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Put, url);
    request.Content = new StreamContent(stream);
    request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);

    HttpResponseMessage response = await _httpClient.SendAsync(request, ct);
    response.EnsureSuccessStatusCode();

    return blobKey;
  }

  public async Task<Stream> DownloadBlobAsync(string blobKey, CancellationToken ct = default)
  {
    string url = $"{_baseUrl}/filer/files/{blobKey}";
    HttpResponseMessage response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
    response.EnsureSuccessStatusCode();

    return await response.Content.ReadAsStreamAsync(ct);
  }

  public async Task DeleteBlobAsync(string blobKey, CancellationToken ct = default)
  {
    string url = $"{_baseUrl}/filer/files/{blobKey}";
    HttpResponseMessage response = await _httpClient.DeleteAsync(url, ct);
    response.EnsureSuccessStatusCode();
  }

  public async Task<bool> BlobExistsAsync(string blobKey, CancellationToken ct = default)
  {
    string url = $"{_baseUrl}/filer/files/{blobKey}";
    using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Head, url);
    HttpResponseMessage response = await _httpClient.SendAsync(request, ct);

    return response.StatusCode == HttpStatusCode.OK;
  }
}

