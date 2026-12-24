using System.Net;
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Health.Checks;
using Scrinium.Infrastructure.Storage.S3;

namespace Scrinium.Containers.Tests;

// S3StorageService against SeaweedFS's S3 gateway, with the app's limited keys (Read, Write and List on one bucket)
// unless a test says otherwise, so every passing case also shows those permissions are enough. Every test uses its own keys.
public sealed class SeaweedFsStorageTests
{
  private const string PngType = "image/png";
  private const string OctetType = "application/octet-stream";
  private const string MissingBucket = "scrinium-no-such-bucket";

  private readonly SeaweedFsFixture _seaweedFs;

  public SeaweedFsStorageTests(SeaweedFsFixture seaweedFs)
  {
    _seaweedFs = seaweedFs;
  }

  [ContainerFact]
  public async Task PutBlobAsync_ThenOpenBlobAsync_ReturnsTheSameBytesAndContentType()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4];
    string key = NewKey();
    S3StorageService storage = await _seaweedFs.StorageAsync(ct);
    using (MemoryStream upload = new(bytes))
    {
      // Stored whole, wherever the stream stands.
      upload.Position = 5;

      await storage.PutBlobAsync(key, upload, PngType, ct);
      StoredBlob? blob = await storage.OpenBlobAsync(key, ct);

      Assert.NotNull(blob);
      await using (blob.Content)
      {
        Assert.Equal(bytes, await ReadAllAsync(blob.Content, ct));
      }

      Assert.Equal(PngType, blob.ContentType);
      Assert.Equal(bytes.Length, blob.Length);
    }
  }

  [ContainerFact]
  public async Task PutBlobAsync_KeyAlreadyUsed_ReplacesTheBlob()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    string key = NewKey();
    S3StorageService storage = await _seaweedFs.StorageAsync(ct);
    using (MemoryStream first = new([1, 2, 3]))
    using (MemoryStream second = new([4]))
    {
      await storage.PutBlobAsync(key, first, OctetType, ct);
      await storage.PutBlobAsync(key, second, PngType, ct);
    }

    StoredBlob? blob = await storage.OpenBlobAsync(key, ct);

    Assert.NotNull(blob);
    await using (blob.Content)
    {
      Assert.Equal([4], await ReadAllAsync(blob.Content, ct));
      Assert.Equal(PngType, blob.ContentType);
    }
  }

  [ContainerFact]
  public async Task DeleteBlobAsync_BlobPutUnderAKey_ExistsUntilDeletedThenIsGone()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    string key = NewKey();
    S3StorageService storage = await _seaweedFs.StorageAsync(ct);
    using (MemoryStream upload = new([1, 2, 3]))
    {
      await storage.PutBlobAsync(key, upload, OctetType, ct);
    }

    StoredBlob? stored = await storage.OpenBlobAsync(key, ct);
    Assert.NotNull(stored);
    await stored.Content.DisposeAsync();

    await storage.DeleteBlobAsync(key, ct);

    Assert.Null(await storage.OpenBlobAsync(key, ct));
  }

  [ContainerFact]
  public async Task DeleteBlobAsync_KeyThatNeverExisted_Succeeds()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    string key = NewKey();
    S3StorageService storage = await _seaweedFs.StorageAsync(ct);

    await storage.DeleteBlobAsync(key, ct);

    Assert.Null(await storage.OpenBlobAsync(key, ct));
  }

  [ContainerFact]
  public async Task PutBlobAsync_FiveMegabytes_RoundTripsIntact()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] bytes = new byte[5 * 1024 * 1024];
    new Random(42).NextBytes(bytes);
    string key = NewKey();
    S3StorageService storage = await _seaweedFs.StorageAsync(ct);
    using (MemoryStream upload = new(bytes))
    {
      await storage.PutBlobAsync(key, upload, OctetType, ct);
      StoredBlob? blob = await storage.OpenBlobAsync(key, ct);

      Assert.NotNull(blob);
      await using (blob.Content)
      {
        Assert.Equal(SHA256.HashData(bytes), await SHA256.HashDataAsync(blob.Content, ct));
      }
    }
  }

  [ContainerFact]
  public async Task PutBlobAsync_OcrWords_RoundTripThroughTheStore()
  {
    // VIEW-2: a page's OCR word boxes are kept as a gzipped blob under their own key.
    CancellationToken ct = TestContext.Current.CancellationToken;
    OcrPage page = new(2550, 3300, [new OcrLine(new OcrBox(300, 400, 900, 440), 0.001, -7, 38, 0, [new OcrWord("Größe", new OcrBox(300, 400, 520, 433), 96), new OcrWord("42", new OcrBox(540, 400, 900, 433), 61)])]);
    string key = OcrWordsKeys.For(new Identity(Guid.NewGuid()), 3);
    S3StorageService storage = await _seaweedFs.StorageAsync(ct);
    using (MemoryStream upload = new(OcrWordsJson.Serialize(page)))
    {
      await storage.PutBlobAsync(key, upload, OcrWordsJson.ContentType, ct);
      StoredBlob? blob = await storage.OpenBlobAsync(key, ct);

      Assert.NotNull(blob);
      await using (blob.Content)
      {
        OcrPage read = OcrWordsJson.Deserialize(await ReadAllAsync(blob.Content, ct));
        Assert.Equal((page.Width, page.Height, page.Text), (read.Width, read.Height, read.Text));
        Assert.Equal(page.Lines[0].Words, read.Lines[0].Words);
      }
    }
  }

  [ContainerFact]
  public async Task PutBlobAsync_KeysOfOneSourceFile_AreListedUnderItsPrefix()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    Identity fileId = new(Guid.CreateVersion7());
    string[] keys = [RenditionKeys.For(fileId, 0, RenditionKind.Page), RenditionKeys.For(fileId, 0, RenditionKind.Thumbnail), SourceFileKeys.For(fileId)];
    S3StorageService storage = await _seaweedFs.StorageAsync(ct);
    foreach (string key in keys.Append(SourceFileKeys.For(new Identity(Guid.CreateVersion7()))))
    {
      using (MemoryStream upload = new([1]))
      {
        await storage.PutBlobAsync(key, upload, OctetType, ct);
      }
    }

    IAmazonS3 admin = await _seaweedFs.ClientAsync(SeaweedFsFixture.AdminAccessKey, SeaweedFsFixture.AdminSecretKey, ct);
    ListObjectsV2Response listed = await admin.ListObjectsV2Async(new ListObjectsV2Request { BucketName = SeaweedFsFixture.Bucket, Prefix = BlobKeyPrefix.For(fileId) }, ct);

    Assert.Equal(keys.Order(StringComparer.Ordinal), listed.S3Objects.Select(o => o.Key).Order(StringComparer.Ordinal));
  }

  [ContainerFact]
  public async Task OpenBlobAsync_KeyThatNeverExisted_ReturnsNull()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    S3StorageService storage = await _seaweedFs.StorageAsync(ct);

    Assert.Null(await storage.OpenBlobAsync(NewKey(), ct));
  }

  [ContainerFact]
  public async Task OpenBlobAsync_MissingBucket_ThrowsInsteadOfReturningNull()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    S3StorageService storage = await MissingBucketAsync(ct);

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => storage.OpenBlobAsync(NewKey(), ct));

    Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
    Assert.Contains("NoSuchBucket", ex.Message, StringComparison.Ordinal);
  }

  [ContainerFact]
  public async Task OpenBlobAsync_WrongSecretKey_ThrowsForbidden()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    S3StorageService storage = new(await _seaweedFs.ClientAsync(SeaweedFsFixture.AppAccessKey, "scrinium-tests-wrong", ct), SeaweedFsFixture.Bucket);

    HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => storage.OpenBlobAsync(NewKey(), ct));

    Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
  }

  [ContainerFact]
  public async Task BlobStorageCheck_BucketExists_IsHealthyAndMissingBucketIsNot()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;

    Assert.Equal(HealthStatus.Healthy, await CheckAsync(await _seaweedFs.StorageAsync(ct), ct));
    Assert.Equal(HealthStatus.Unhealthy, await CheckAsync(await MissingBucketAsync(ct), ct));
  }

  // Through the health check service, which turns the check's exception into its failure status.
  private static async Task<HealthStatus> CheckAsync(S3StorageService storage, CancellationToken ct)
  {
    ServiceCollection services = new();
    services.AddLogging();
    services.AddHealthChecks().AddCheck("blob-storage", new BlobStorageCheck(storage));
    await using (ServiceProvider provider = services.BuildServiceProvider())
    {
      return (await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(ct)).Status;
    }
  }

  // The administrator's keys: the app's are refused outside their own bucket before the store looks for it.
  private async Task<S3StorageService> MissingBucketAsync(CancellationToken ct) =>
    new(await _seaweedFs.ClientAsync(SeaweedFsFixture.AdminAccessKey, SeaweedFsFixture.AdminSecretKey, ct), MissingBucket);

  private static string NewKey() => "test/" + Guid.NewGuid().ToString("N");

  private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
  {
    using (MemoryStream copy = new())
    {
      await stream.CopyToAsync(copy, ct);
      return copy.ToArray();
    }
  }
}