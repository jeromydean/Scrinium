using System.Net;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Moq;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Storage.S3;

namespace Scrinium.Infrastructure.Tests;

public sealed class S3StorageServiceTests
{
  private const string Bucket = "test-bucket";
  private const string Key = "files/7c/0193f0a1b2c37d4e8f50a1b2c3d4e57c/source";

  private readonly Mock<IAmazonS3> _s3 = new(MockBehavior.Strict);

  [Fact]
  public async Task PutBlobAsync_SeekableStream_SendsAPlainRequestAndLeavesTheStreamOpen()
  {
    PutObjectRequest? sent = null;
    _s3.Setup(s => s.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
      .Callback((PutObjectRequest request, CancellationToken _) => sent = request)
      .ReturnsAsync(new PutObjectResponse());

    using (MemoryStream stream = new([1, 2, 3]))
    {
      await Service().PutBlobAsync(Key, stream, "image/png", TestContext.Current.CancellationToken);

      Assert.NotNull(sent);
      Assert.Equal((Bucket, Key, "image/png"), (sent.BucketName, sent.Key, sent.ContentType));
      Assert.Same(stream, sent.InputStream);
      Assert.False(sent.AutoCloseStream);
      Assert.True(sent.AutoResetStreamPosition);
      Assert.False(sent.UseChunkEncoding);
      Assert.True(stream.CanRead);
    }
  }

  [Fact]
  public async Task PutBlobAsync_StreamThatCannotSeek_ThrowsArgumentExceptionAndSendsNothing()
  {
    using (ForwardOnlyStream stream = new())
    {
      ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(
        () => Service().PutBlobAsync(Key, stream, "image/png", TestContext.Current.CancellationToken));

      Assert.Equal("stream", ex.ParamName);
    }

    _s3.VerifyNoOtherCalls();
  }

  [Fact]
  public async Task PutBlobAsync_NullStreamOrBlankContentType_Throws()
  {
    using (MemoryStream stream = new([1]))
    {
      // null! deliberately violates the contract to test the guard clause.
      await Assert.ThrowsAsync<ArgumentNullException>(() => Service().PutBlobAsync(Key, null!, "image/png", TestContext.Current.CancellationToken));
      await Assert.ThrowsAsync<ArgumentException>(() => Service().PutBlobAsync(Key, stream, " ", TestContext.Current.CancellationToken));
    }

    _s3.VerifyNoOtherCalls();
  }

  [Theory]
  [InlineData("")]
  [InlineData("  ")]
  [InlineData(null)]
  public async Task EveryCall_BlankOrTooLongKey_ThrowsArgumentExceptionAndSendsNothing(string? key)
  {
    // null stands for a key that is too long in bytes though not in characters: 1025 bytes, 513 characters.
    string badKey = key ?? new string('é', 512) + "a";
    using (MemoryStream stream = new([1]))
    {
      await Assert.ThrowsAsync<ArgumentException>(() => Service().PutBlobAsync(badKey, stream, "image/png", TestContext.Current.CancellationToken));
    }

    await Assert.ThrowsAsync<ArgumentException>(() => Service().OpenBlobAsync(badKey, TestContext.Current.CancellationToken));
    await Assert.ThrowsAsync<ArgumentException>(() => Service().DeleteBlobAsync(badKey, TestContext.Current.CancellationToken));
    _s3.VerifyNoOtherCalls();
  }

  [Fact]
  public async Task DeleteBlobAsync_LongestAllowedKey_IsSent()
  {
    string key = new('k', 1024);
    _s3.Setup(s => s.DeleteObjectAsync(Bucket, key, It.IsAny<CancellationToken>())).ReturnsAsync(new DeleteObjectResponse());

    await Service().DeleteBlobAsync(key, TestContext.Current.CancellationToken);

    _s3.Verify(s => s.DeleteObjectAsync(Bucket, key, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task OpenBlobAsync_StoredBlob_ReturnsItsTypeLengthAndBytes()
  {
    SetupGet(Response(new MemoryStream([1, 2, 3])));

    StoredBlob? blob = await Service().OpenBlobAsync(Key, TestContext.Current.CancellationToken);

    Assert.NotNull(blob);
    Assert.Equal(("image/png", (long?)3), (blob.ContentType, blob.Length));
    using (MemoryStream copy = new())
    {
      await blob.Content.CopyToAsync(copy, TestContext.Current.CancellationToken);
      Assert.Equal([1, 2, 3], copy.ToArray());
    }
  }

  [Fact]
  public async Task OpenBlobAsync_ContentDisposed_DisposesTheResponse()
  {
    TrackedResponse response = new() { ResponseStream = new MemoryStream([1]) };
    SetupGet(response);
    StoredBlob? blob = await Service().OpenBlobAsync(Key, TestContext.Current.CancellationToken);
    Assert.NotNull(blob);
    Assert.False(response.Disposed);

    await blob.Content.DisposeAsync();

    Assert.True(response.Disposed);
  }

  [Fact]
  public async Task OpenBlobAsync_NoSuchKey_ReturnsNull()
  {
    SetupGetFailure(StoreError("NoSuchKey", HttpStatusCode.NotFound));

    Assert.Null(await Service().OpenBlobAsync(Key, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task OpenBlobAsync_NoSuchKeyException_ReturnsNull()
  {
    SetupGetFailure(new NoSuchKeyException("The specified key does not exist."));

    Assert.Null(await Service().OpenBlobAsync(Key, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData("NoSuchBucket", HttpStatusCode.NotFound)]
  [InlineData("AccessDenied", HttpStatusCode.Forbidden)]
  public async Task OpenBlobAsync_OtherStoreError_ThrowsHttpRequestExceptionNamingIt(string errorCode, HttpStatusCode status)
  {
    AmazonS3Exception error = StoreError(errorCode, status);
    SetupGetFailure(error);

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => Service().OpenBlobAsync(Key, TestContext.Current.CancellationToken));

    Assert.Equal(status, ex.StatusCode);
    Assert.Same(error, ex.InnerException);
    Assert.Equal($"S3 GetObject of '{Key}' in bucket '{Bucket}' failed: {errorCode} ({(int)status}).", ex.Message);
  }

  [Fact]
  public async Task PutAndDelete_StoreError_ThrowHttpRequestExceptionNamingTheOperation()
  {
    _s3.Setup(s => s.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(StoreError("SlowDown", HttpStatusCode.ServiceUnavailable));
    _s3.Setup(s => s.DeleteObjectAsync(Bucket, Key, It.IsAny<CancellationToken>())).ThrowsAsync(StoreError("AccessDenied", HttpStatusCode.Forbidden));

    using (MemoryStream stream = new([1]))
    {
      HttpRequestException put = await Assert.ThrowsAsync<HttpRequestException>(() => Service().PutBlobAsync(Key, stream, "image/png", TestContext.Current.CancellationToken));
      Assert.Equal(HttpStatusCode.ServiceUnavailable, put.StatusCode);
      Assert.Contains("PutObject", put.Message, StringComparison.Ordinal);
    }

    HttpRequestException delete = await Assert.ThrowsAsync<HttpRequestException>(() => Service().DeleteBlobAsync(Key, TestContext.Current.CancellationToken));
    Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
    Assert.Contains("DeleteObject", delete.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task OpenBlobAsync_NetworkFailure_ThrowsHttpRequestExceptionWithoutAStatus()
  {
    AmazonClientException failure = new("connection refused");
    SetupGetFailure(failure);

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => Service().OpenBlobAsync(Key, TestContext.Current.CancellationToken));

    Assert.Null(ex.StatusCode);
    Assert.Same(failure, ex.InnerException);
  }

  [Fact]
  public async Task OpenBlobAsync_CancelledByTheCaller_ThrowsOperationCanceledException()
  {
    using (CancellationTokenSource cancelled = new())
    {
      await cancelled.CancelAsync();
      SetupGetFailure(new OperationCanceledException(cancelled.Token));

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().OpenBlobAsync(Key, cancelled.Token));
    }
  }

  [Fact]
  public async Task DeleteBlobAsync_Key_SendsTheBucketAndKey()
  {
    _s3.Setup(s => s.DeleteObjectAsync(Bucket, Key, It.IsAny<CancellationToken>())).ReturnsAsync(new DeleteObjectResponse());

    await Service().DeleteBlobAsync(Key, TestContext.Current.CancellationToken);

    _s3.Verify(s => s.DeleteObjectAsync(Bucket, Key, It.IsAny<CancellationToken>()), Times.Once);
  }

  // The rest runs the real SDK client over a fake HTTP handler, to check what the SDK does with our settings.

  [Fact]
  public async Task PutBlobAsync_ServiceUnavailableThenOk_IsRetriedWithTheWholeBodyFromTheStart()
  {
    using (ScriptedHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), _ => new HttpResponseMessage(HttpStatusCode.OK)))
    using (AmazonS3Client client = Client(handler))
    using (MemoryStream stream = new(Encoding.ASCII.GetBytes("content")))
    {
      stream.Position = 3;

      await new S3StorageService(client, Bucket).PutBlobAsync(Key, stream, "text/plain", TestContext.Current.CancellationToken);

      Assert.Equal(["content", "content"], handler.Bodies);
      Assert.Equal("http://store.test/" + Bucket + "/" + Key, handler.LastUrl);
      Assert.True(stream.CanRead);
    }
  }

  [Fact]
  public async Task OpenBlobAsync_ConnectionFails_ThrowsHttpRequestExceptionWithoutAStatus()
  {
    using (ScriptedHandler handler = new(_ => throw new HttpRequestException("refused", new IOException("reset"))))
    using (AmazonS3Client client = Client(handler, maxRetries: 0))
    {
      HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(
        () => new S3StorageService(client, Bucket).OpenBlobAsync(Key, TestContext.Current.CancellationToken));

      Assert.Null(ex.StatusCode);
      Assert.Contains(Key, ex.Message, StringComparison.Ordinal);
    }
  }

  [Fact]
  public async Task OpenBlobAsync_AttemptTimesOut_ThrowsHttpRequestExceptionNotACancellation()
  {
    using (ScriptedHandler handler = new() { Hang = true })
    using (AmazonS3Client client = Client(handler, maxRetries: 0, TimeSpan.FromMilliseconds(100)))
    {
      HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(
        () => new S3StorageService(client, Bucket).OpenBlobAsync(Key, TestContext.Current.CancellationToken));

      Assert.Null(ex.StatusCode);
      Assert.Contains(Key, ex.Message, StringComparison.Ordinal);
    }
  }

  [Fact]
  public async Task OpenBlobAsync_CancelledWhileWaiting_ThrowsOperationCanceledException()
  {
    using (ScriptedHandler handler = new() { Hang = true })
    using (AmazonS3Client client = Client(handler))
    using (CancellationTokenSource cancel = new())
    {
      Task<StoredBlob?> open = new S3StorageService(client, Bucket).OpenBlobAsync(Key, cancel.Token);
      await cancel.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
    }
  }

  [Fact]
  public void Constructor_BadArguments_Throw()
  {
    Assert.Throws<ArgumentNullException>(() => new S3StorageService(null!, Bucket)); // null! tests the guard.
    Assert.Throws<ArgumentException>(() => new S3StorageService(_s3.Object, " "));
  }

  private S3StorageService Service() => new(_s3.Object, Bucket);

  private void SetupGet(GetObjectResponse response) =>
    _s3.Setup(s => s.GetObjectAsync(Bucket, Key, It.IsAny<CancellationToken>())).ReturnsAsync(response);

  private void SetupGetFailure(Exception failure) =>
    _s3.Setup(s => s.GetObjectAsync(Bucket, Key, It.IsAny<CancellationToken>())).ThrowsAsync(failure);

  private static GetObjectResponse Response(MemoryStream body)
  {
    GetObjectResponse response = new() { ResponseStream = body, ContentLength = body.Length };
    response.Headers.ContentType = "image/png";
    return response;
  }

  private static AmazonS3Exception StoreError(string errorCode, HttpStatusCode status) =>
    new("The store says no.", ErrorType.Sender, errorCode, "request-1", status);

  private static AmazonS3Client Client(ScriptedHandler handler, int maxRetries = 3, TimeSpan? timeout = null)
  {
    AmazonS3Config config = S3StorageServiceCollectionExtensions.CreateConfig(new S3StorageOptions
    {
      ServiceUrl = "http://store.test/",
      MaxRetries = maxRetries,
      AttemptTimeout = timeout ?? TimeSpan.FromSeconds(60),
    });
    config.HttpClientFactory = new HandlerClientFactory(handler);
    return new AmazonS3Client(new BasicAWSCredentials("test-key", "test-secret"), config);
  }

  private sealed class HandlerClientFactory(HttpMessageHandler handler) : HttpClientFactory
  {
    public override HttpClient CreateHttpClient(IClientConfig clientConfig) =>
      new(handler, disposeHandler: false) { Timeout = clientConfig.Timeout ?? Timeout.InfiniteTimeSpan };
  }

  // Answers each request with the next answer (the last one repeats), or hangs until cancelled.
  private sealed class ScriptedHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] answers) : HttpMessageHandler
  {
    private int _next;

    public bool Hang { get; init; }

    public List<string> Bodies { get; } = [];

    public string? LastUrl { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      LastUrl = request.RequestUri?.ToString();
      if (request.Content is not null)
      {
        Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
      }

      if (Hang)
      {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
      }

      HttpResponseMessage response = answers[Math.Min(_next, answers.Length - 1)](request);
      _next++;
      response.RequestMessage = request;
      return response;
    }
  }

  // The SDK's Dispose isn't virtual; implementing the interface again catches a call through IDisposable.
  private sealed class TrackedResponse : GetObjectResponse, IDisposable
  {
    public bool Disposed { get; private set; }

    void IDisposable.Dispose()
    {
      Disposed = true;
      Dispose();
    }
  }

  private sealed class ForwardOnlyStream : MemoryStream
  {
    public override bool CanSeek => false;
  }
}