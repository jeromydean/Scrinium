using System.Net;
using System.Text;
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

  private static SeaweedFSStorageService CreateService(RecordingHttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Filer });
}