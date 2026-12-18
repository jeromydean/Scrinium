using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Storage.SeaweedFS;

namespace Scrinium.Infrastructure.Tests;

public class SeaweedFSStorageServiceTests
{
  private static readonly Uri Filer = new("http://filer.test/");

  [Fact]
  public async Task PutBlobAsync_Key_PutsContentUnderThatKey()
  {
    RecordingHttpMessageHandler handler = new();
    SeaweedFSStorageService service = CreateService(handler);

    using (MemoryStream stream = new(Encoding.UTF8.GetBytes("image")))
    {
      await service.PutBlobAsync("abc-0-thumbnail", stream, "image/png", TestContext.Current.CancellationToken);
    }

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Put, method);
    Assert.Equal("http://filer.test/filer/files/abc-0-thumbnail", uri.ToString());
    Assert.Equal("image", body);
  }

  [Fact]
  public async Task PutBlobAsync_CallerStream_IsLeftOpen()
  {
    SeaweedFSStorageService service = CreateService(new RecordingHttpMessageHandler());

    using (MemoryStream stream = new(Encoding.UTF8.GetBytes("image")))
    {
      await service.PutBlobAsync("abc-0-thumbnail", stream, "image/png", TestContext.Current.CancellationToken);

      // The caller owns the stream; ingestion rewinds and reads it again after uploading.
      Assert.True(stream.CanRead);
      stream.Position = 0;
    }
  }

  [Fact]
  public async Task UploadBlobAsync_CallerStream_IsLeftOpen()
  {
    SeaweedFSStorageService service = CreateService(new RecordingHttpMessageHandler());

    using (MemoryStream stream = new(Encoding.UTF8.GetBytes("%PDF-1.4")))
    {
      await service.UploadBlobAsync(stream, "application/pdf", TestContext.Current.CancellationToken);

      Assert.True(stream.CanRead);
      stream.Position = 0;
    }
  }

  [Fact]
  public async Task PutBlobAsync_KeyWithPathCharacters_IsEscapedIntoOneSegment()
  {
    RecordingHttpMessageHandler handler = new();
    SeaweedFSStorageService service = CreateService(handler);

    using (MemoryStream stream = new([1]))
    {
      await service.PutBlobAsync("../x?y", stream, "image/png", TestContext.Current.CancellationToken);
    }

    Assert.Equal("/filer/files/..%2Fx%3Fy", handler.Requests[0].Uri.AbsolutePath);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public async Task PutBlobAsync_BlankKey_ThrowsArgumentException(string blobKey)
  {
    SeaweedFSStorageService service = CreateService(new RecordingHttpMessageHandler());

    using (MemoryStream stream = new([1]))
    {
      await Assert.ThrowsAsync<ArgumentException>(() => service.PutBlobAsync(blobKey, stream, "image/png", TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task PutBlobAsync_FilerError_ThrowsHttpRequestException()
  {
    SeaweedFSStorageService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.InternalServerError));

    using (MemoryStream stream = new([1]))
    {
      await Assert.ThrowsAsync<HttpRequestException>(() => service.PutBlobAsync("k", stream, "image/png", TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task UploadBlobAsync_Stream_PutsUnderNewGuidKeyAndReturnsIt()
  {
    RecordingHttpMessageHandler handler = new();
    SeaweedFSStorageService service = CreateService(handler);

    string key;
    using (MemoryStream stream = new([1]))
    {
      key = await service.UploadBlobAsync(stream, "application/pdf", TestContext.Current.CancellationToken);
    }

    Assert.True(Guid.TryParse(key, out _));
    Assert.Equal("/filer/files/" + key, handler.Requests[0].Uri.AbsolutePath);
  }

  [Fact]
  public async Task OpenBlobAsync_Found_ReturnsContentTypeLengthAndBytes()
  {
    byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
    CannedResponseHandler handler = new(HttpStatusCode.OK, bytes, "image/png");
    SeaweedFSStorageService service = new(new HttpClient(handler) { BaseAddress = Filer });

    StoredBlob? blob = await service.OpenBlobAsync("abc-0-thumbnail", TestContext.Current.CancellationToken);

    Assert.NotNull(blob);
    await using (blob.Content)
    {
      Assert.Equal("image/png", blob.ContentType);
      Assert.Equal(bytes.Length, blob.Length);
      using (MemoryStream copy = new())
      {
        await blob.Content.CopyToAsync(copy, TestContext.Current.CancellationToken);
        Assert.Equal(bytes, copy.ToArray());
      }
    }

    Assert.Equal(HttpMethod.Get, handler.LastRequest?.Method);
  }

  [Fact]
  public async Task OpenBlobAsync_NotFound_ReturnsNull()
  {
    SeaweedFSStorageService service = CreateService(new RecordingHttpMessageHandler("", HttpStatusCode.NotFound));

    StoredBlob? blob = await service.OpenBlobAsync("abc-0-page", TestContext.Current.CancellationToken);

    Assert.Null(blob);
  }

  [Fact]
  public async Task OpenBlobAsync_FilerError_ThrowsHttpRequestException()
  {
    SeaweedFSStorageService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.InternalServerError));

    await Assert.ThrowsAsync<HttpRequestException>(() => service.OpenBlobAsync("abc-0-page", TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task OpenBlobAsync_KeyWithPathCharacters_IsEscapedIntoOneSegment()
  {
    RecordingHttpMessageHandler handler = new();
    SeaweedFSStorageService service = CreateService(handler);

    StoredBlob? blob = await service.OpenBlobAsync("../x?y", TestContext.Current.CancellationToken);
    blob?.Content.Dispose();

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("/filer/files/..%2Fx%3Fy", uri.AbsolutePath);
  }

  [Fact]
  public async Task OpenBlobAsync_DisposingContent_DisposesResponse()
  {
    CannedResponseHandler handler = new(HttpStatusCode.OK, [1, 2, 3], "application/pdf");
    SeaweedFSStorageService service = new(new HttpClient(handler) { BaseAddress = Filer });

    StoredBlob? blob = await service.OpenBlobAsync("abc-0-page", TestContext.Current.CancellationToken);
    Assert.NotNull(blob);
    Assert.False(handler.LastContent?.IsDisposed);

    await blob.Content.DisposeAsync();

    Assert.True(handler.LastContent?.IsDisposed);
  }

  private static SeaweedFSStorageService CreateService(RecordingHttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Filer });

  /// <summary>Answers every request with fixed bytes and a content type, and remembers the content it sent.</summary>
  private sealed class CannedResponseHandler(HttpStatusCode statusCode, byte[] body, string contentType) : HttpMessageHandler
  {
    public HttpRequestMessage? LastRequest { get; private set; }

    public TrackingContent? LastContent { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      LastRequest = request;
      LastContent = new TrackingContent(body);
      LastContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
      return Task.FromResult(new HttpResponseMessage(statusCode) { Content = LastContent });
    }
  }

  /// <summary>Byte content that records when it is disposed (disposing a response disposes its content).</summary>
  private sealed class TrackingContent(byte[] body) : ByteArrayContent(body)
  {
    public bool IsDisposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
      IsDisposed = true;
      base.Dispose(disposing);
    }
  }
}